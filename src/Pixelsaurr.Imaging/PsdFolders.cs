using System.Buffers.Binary;
using System.Text;
using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Raster;

namespace Pixelsaurr.Imaging;

/// <summary>A layer of a PSD, or the start or end of one of its folders.</summary>
/// <param name="IsEmpty">It has no pixels, and Magick.NET leaves it out.</param>
internal sealed record PsdRecord(PsdRecordKind Kind, string Name, bool IsVisible, double Opacity, BlendMode BlendMode, bool IsCollapsed, bool IsEmpty, LayerMask? Mask);

internal enum PsdRecordKind
{
    Layer,

    /// <summary>Comes after what the folder has inside, and says what it is like.</summary>
    Folder,

    /// <summary>Comes before what the folder has inside.</summary>
    FolderEnd,
}

/// <summary>
/// Reads from a PSD what Magick.NET does not give: its folders. Follows the "Layer records" and "Section divider setting"
/// parts of Adobe's published file format specification. Pixels still come from Magick.NET.
/// </summary>
internal static class PsdFolders
{
    /// <summary>The records in the order of the file, bottom to top; null when they cannot be read.</summary>
    public static IReadOnlyList<PsdRecord>? Read(string path)
    {
        try
        {
            using var stream = File.OpenRead(path);
            return new Reader(stream).Read();
        }
        catch (Exception e) when (e is IOException or InvalidDataException or OverflowException or ArgumentException)
        {
            return null;
        }
    }

    private sealed class Reader(Stream stream)
    {
        private const int UserMask = -2;

        private bool _isLarge;
        private int _width;
        private int _height;
        private int _depth;

        private sealed record Raw(PsdRecordKind Kind, string Name, byte Flags, byte Opacity, string Blend, bool IsCollapsed, bool IsEmpty,
            List<(int Id, long Length)> Channels, (PixelRect Rect, byte Default, bool IsOff)? Mask);

        public List<PsdRecord>? Read()
        {
            if (Text(4) != "8BPS")
            {
                return null;
            }

            _isLarge = U16() == 2;
            Skip(6 + 2);
            (_height, _width) = (I32(), I32());
            _depth = U16();
            Skip(2);
            Skip(U32());
            Skip(U32());
            if (Length() == 0)
            {
                return null;
            }

            if (Length() == 0 && !GoToLayers())
            {
                return null;
            }

            var count = Math.Abs((int)(short)U16());
            var raw = Enumerable.Range(0, count).Select(_ => Record()).ToList();
            return raw.Select(ToRecord).ToList();
        }

        /// <summary>With 16 and 32 bits per channel the layers are in a block of their own, further on.</summary>
        private bool GoToLayers()
        {
            Skip(U32());
            while (stream.Position + 12 <= stream.Length)
            {
                if (Text(4) is not ("8BIM" or "8B64"))
                {
                    return false;
                }

                var key = Text(4);
                var length = _isLarge && key is "Lr16" or "Lr32" ? checked((long)U64()) : U32();
                if (key is "Lr16" or "Lr32" or "Layr")
                {
                    return true;
                }

                Skip((length + 3) / 4 * 4);
            }

            return false;
        }

        private Raw Record()
        {
            var (top, left, bottom, right) = (I32(), I32(), I32(), I32());
            var channels = Enumerable.Range(0, U16()).Select(_ => ((int)(short)U16(), Length())).ToList();
            if (Text(4) != "8BIM")
            {
                throw new InvalidDataException("layer record");
            }

            var blend = Text(4);
            var opacity = Byte();
            Skip(1);
            var flags = Byte();
            Skip(1);
            var end = U32() + stream.Position;
            var mask = Mask();
            Skip(U32());
            var name = PascalName();
            var (kind, collapsed) = (PsdRecordKind.Layer, false);
            while (stream.Position + 12 <= end)
            {
                Skip(4);
                var key = Text(4);
                var length = _isLarge && key is "LMsk" or "Lr16" or "Lr32" or "Layr" or "Mt16" or "Mt32" or "Mtrn" or "Alph" or "FMsk" or "lnk2" or "FEid" or "FXid" or "PxSD"
                    ? checked((long)U64())
                    : U32();
                var next = stream.Position + length;
                switch (key)
                {
                    case "luni":
                        name = Encoding.BigEndianUnicode.GetString(Bytes(checked((int)Math.Min(U32() * 2L, length - 4)))).TrimEnd('\0');
                        break;
                    case "lsct" or "lsdk":
                        (kind, collapsed) = U32() switch
                        {
                            1 => (PsdRecordKind.Folder, false),
                            2 => (PsdRecordKind.Folder, true),
                            3 => (PsdRecordKind.FolderEnd, false),
                            _ => (kind, collapsed),
                        };
                        if (length >= 12)
                        {
                            Skip(4);
                            blend = Text(4);
                        }

                        break;
                }

                stream.Position = next;
            }

            stream.Position = end;
            return new Raw(kind, name, flags, opacity, blend, collapsed, bottom <= top || right <= left, channels, mask);
        }

        private (PixelRect Rect, byte Default, bool IsOff)? Mask()
        {
            var length = U32();
            var end = stream.Position + length;
            if (length < 18)
            {
                stream.Position = end;
                return null;
            }

            var (top, left, bottom, right) = (I32(), I32(), I32(), I32());
            var result = (PixelRect.FromEdges(left, top, right, bottom), Byte(), (Byte() & 2) != 0);
            stream.Position = end;
            return result;
        }

        /// <summary>The channels of the records come one after another, in the same order.</summary>
        private PsdRecord ToRecord(Raw raw)
        {
            LayerMask? mask = null;
            foreach (var (id, length) in raw.Channels)
            {
                var end = stream.Position + length;
                if (id == UserMask && raw is { Kind: PsdRecordKind.Folder, Mask: { IsOff: false } place } && _depth == 8)
                {
                    mask = ReadMask(place.Rect, place.Default, length);
                }

                stream.Position = end;
            }

            return new PsdRecord(raw.Kind, raw.Name, (raw.Flags & 2) == 0, raw.Opacity / 255.0, Blend(raw.Blend), raw.IsCollapsed, raw.IsEmpty, mask);
        }

        /// <summary>Null when it hides nothing, or is compressed in a way that folders do not have.</summary>
        private LayerMask? ReadMask(PixelRect rect, byte around, long length)
        {
            const int Plain = 0;
            const int PackBits = 1;
            var compression = length >= 2 ? U16() : -1;
            var canvas = new PixelRect(0, 0, _width, _height);
            if (compression is not (Plain or PackBits) || canvas.Area > ImageImporter.MaxPixels || rect.Width < 0 || rect.Height < 0)
            {
                return null;
            }

            var mask = LayerMask.Filled(_width, _height, around);
            int[] sizes = compression == PackBits ? [.. Enumerable.Range(0, rect.Height).Select(_ => _isLarge ? checked((int)U32()) : U16())] : [];
            var row = new byte[rect.Width];
            for (var y = 0; y < rect.Height; y++)
            {
                if (compression == PackBits)
                {
                    Unpack(Bytes(sizes[y]), row);
                }
                else
                {
                    stream.ReadExactly(row);
                }

                var part = (rect with { Y = rect.Y + y, Height = 1 }).Intersect(canvas);
                if (!part.IsEmpty)
                {
                    row.AsSpan(part.X - rect.X, part.Width).CopyTo(mask.Coverage.AsSpan((part.Y * _width) + part.X));
                }
            }

            return mask.Coverage.AsSpan().ContainsAnyExcept((byte)255) ? mask : null;
        }

        private static void Unpack(ReadOnlySpan<byte> packed, Span<byte> row)
        {
            while (!packed.IsEmpty && !row.IsEmpty)
            {
                var count = (sbyte)packed[0];
                packed = packed[1..];
                if (count >= 0)
                {
                    var length = Math.Min(count + 1, Math.Min(packed.Length, row.Length));
                    packed[..length].CopyTo(row);
                    packed = packed[length..];
                    row = row[length..];
                }
                else if (count != sbyte.MinValue && !packed.IsEmpty)
                {
                    var length = Math.Min(1 - count, row.Length);
                    row[..length].Fill(packed[0]);
                    packed = packed[1..];
                    row = row[length..];
                }
            }
        }

        private static BlendMode Blend(string key) => key switch
        {
            "mul " => BlendMode.Multiply,
            "scrn" => BlendMode.Screen,
            "over" => BlendMode.Overlay,
            "dark" => BlendMode.Darken,
            "lite" => BlendMode.Lighten,
            _ => BlendMode.Normal,
        };

        private string PascalName()
        {
            var length = Byte();
            var name = Encoding.Latin1.GetString(Bytes(length));
            Skip((4 - ((length + 1) % 4)) % 4);
            return name;
        }

        private byte[] Bytes(int count)
        {
            if (count < 0 || count > stream.Length - stream.Position)
            {
                throw new InvalidDataException("the file is cut");
            }

            var bytes = new byte[count];
            stream.ReadExactly(bytes);
            return bytes;
        }

        private string Text(int count) => Encoding.ASCII.GetString(Bytes(count));

        private byte Byte() => Bytes(1)[0];

        private ushort U16() => BinaryPrimitives.ReadUInt16BigEndian(Bytes(2));

        private int I32() => BinaryPrimitives.ReadInt32BigEndian(Bytes(4));

        private uint U32() => BinaryPrimitives.ReadUInt32BigEndian(Bytes(4));

        private ulong U64() => BinaryPrimitives.ReadUInt64BigEndian(Bytes(8));

        /// <summary>A length that takes 8 bytes in large documents (PSB).</summary>
        private long Length() => _isLarge ? checked((long)U64()) : U32();

        private void Skip(long count)
        {
            if (count < 0 || count > stream.Length - stream.Position)
            {
                throw new InvalidDataException("the file is cut");
            }

            stream.Position += count;
        }
    }
}
