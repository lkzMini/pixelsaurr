using Pixelsaurr.Core.Documents;
using Pixelsaurr.Core.Projects;

namespace Pixelsaurr.Core.Tests;

/// <summary>Stores raw pixels with a tiny header instead of PNG, so Core tests need no native image library.</summary>
internal sealed class RawCodec : IRasterCodec
{
    private static readonly byte[] Magic = "RAW1"u8.ToArray();

    public byte[] EncodePng(PixelBuffer pixels) =>
        [.. Magic, .. BitConverter.GetBytes(pixels.Width), .. BitConverter.GetBytes(pixels.Height), .. pixels.Pixels];

    public PixelBuffer DecodePng(byte[] png)
    {
        if (png.Length < 12 || !png.AsSpan(0, 4).SequenceEqual(Magic))
        {
            throw new InvalidDataException("bad raw image");
        }

        return new PixelBuffer(BitConverter.ToInt32(png, 4), BitConverter.ToInt32(png, 8), png[12..]);
    }
}

internal sealed class TempDirectory : IDisposable
{
    public TempDirectory()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "pixelsaurr-tests-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string File(string name) => System.IO.Path.Combine(Path, name);

    public void Dispose()
    {
        if (Directory.Exists(Path))
        {
            Directory.Delete(Path, recursive: true);
        }
    }
}
