using System.Buffers.Binary;
using System.Text;
using Pixelsaurr.Core.Documents;

namespace Pixelsaurr.Imaging;

/// <summary>
/// Extracts EXIF and XMP from JPEG, PNG and WebP containers without decoding pixels and without
/// loading Magick.NET (keeps memory low when opening the common formats through Skia).
/// </summary>
public static class MetadataReader
{
    private static readonly byte[] ExifHeader = "Exif\0\0"u8.ToArray();
    private static readonly byte[] XmpHeader = "http://ns.adobe.com/xap/1.0/\0"u8.ToArray();

    public static ImageMetadata? Read(string path)
    {
        try
        {
            var bytes = File.ReadAllBytes(path);
            var (exif, xmp) = bytes switch
            {
                [0xFF, 0xD8, ..] => Jpeg(bytes),
                [0x89, 0x50, 0x4E, 0x47, ..] => Png(bytes),
                [(byte)'R', (byte)'I', (byte)'F', (byte)'F', _, _, _, _, (byte)'W', (byte)'E', (byte)'B', (byte)'P', ..] => WebP(bytes),
                _ => (null, null),
            };
            var metadata = new ImageMetadata(exif, xmp);
            return metadata.IsEmpty ? null : metadata;
        }
        catch (Exception e) when (e is IOException or ArgumentOutOfRangeException or IndexOutOfRangeException)
        {
            return null;
        }
    }

    /// <summary>EXIF as Magick expects it: the TIFF block preceded by "Exif\0\0".</summary>
    private static (byte[]? Exif, byte[]? Xmp) Jpeg(byte[] data)
    {
        byte[]? exif = null;
        byte[]? xmp = null;
        var i = 2;
        while (i + 4 <= data.Length && data[i] == 0xFF)
        {
            var marker = data[i + 1];
            if (marker is 0xDA or 0xD9)
            {
                break;
            }

            var length = BinaryPrimitives.ReadUInt16BigEndian(data.AsSpan(i + 2));
            var segment = data.AsSpan(i + 4, length - 2);
            if (marker == 0xE1 && segment.StartsWith(ExifHeader))
            {
                exif ??= segment.ToArray();
            }
            else if (marker == 0xE1 && segment.StartsWith(XmpHeader))
            {
                xmp ??= segment[XmpHeader.Length..].ToArray();
            }

            i += 2 + length;
        }

        return (exif, xmp);
    }

    private static (byte[]? Exif, byte[]? Xmp) Png(byte[] data)
    {
        byte[]? exif = null;
        byte[]? xmp = null;
        var i = 8;
        while (i + 12 <= data.Length)
        {
            var length = (int)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(i));
            var type = Encoding.ASCII.GetString(data, i + 4, 4);
            var chunk = data.AsSpan(i + 8, length);
            if (type == "eXIf")
            {
                exif = [.. ExifHeader, .. chunk];
            }
            else if (type == "iTXt" && chunk.StartsWith("XML:com.adobe.xmp\0"u8))
            {
                // keyword\0 compression-flag compression-method language\0 translated\0 text
                var rest = chunk["XML:com.adobe.xmp\0"u8.Length..];
                if (rest[0] == 0)
                {
                    rest = rest[2..];
                    rest = rest[(rest.IndexOf((byte)0) + 1)..];
                    xmp = rest[(rest.IndexOf((byte)0) + 1)..].ToArray();
                }
            }
            else if (type == "IDAT")
            {
                break;
            }

            i += 12 + length;
        }

        return (exif, xmp);
    }

    private static (byte[]? Exif, byte[]? Xmp) WebP(byte[] data)
    {
        byte[]? exif = null;
        byte[]? xmp = null;
        var i = 12;
        while (i + 8 <= data.Length)
        {
            var type = Encoding.ASCII.GetString(data, i, 4);
            var length = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(i + 4));
            var chunk = data.AsSpan(i + 8, Math.Min(length, data.Length - i - 8));
            if (type == "EXIF")
            {
                exif = chunk.StartsWith(ExifHeader) ? chunk.ToArray() : [.. ExifHeader, .. chunk];
            }
            else if (type == "XMP ")
            {
                xmp = chunk.ToArray();
            }

            i += 8 + length + (length & 1);
        }

        return (exif, xmp);
    }
}
