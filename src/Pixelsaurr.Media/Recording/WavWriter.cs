using System.Buffers.Binary;
using System.Runtime.InteropServices;
using Pixelsaurr.Media.Audio;

namespace Pixelsaurr.Media.Recording;

/// <summary>
/// 48 kHz mono 16-bit WAV written in place: the header sizes are updated after each block, and only after the block was
/// written, so the file is playable at any moment, also after a crash or a full disk.
/// </summary>
internal sealed class WavWriter : IDisposable
{
    public const int HeaderBytes = 44;
    private const long MaxDataBytes = uint.MaxValue - HeaderBytes;
    private const int LinuxNoSpace = 28;
    private const int WindowsHandleDiskFull = unchecked((int)0x80070027);
    private const int WindowsDiskFull = unchecked((int)0x80070070);

    private readonly Stream _stream;
    private long _dataBytes;

    public WavWriter(string path, Stream stream)
    {
        Path = path;
        _stream = stream;
        Span<byte> header = stackalloc byte[HeaderBytes];
        "RIFF"u8.CopyTo(header);
        BinaryPrimitives.WriteUInt32LittleEndian(header[4..], HeaderBytes - 8);
        "WAVEfmt "u8.CopyTo(header[8..]);
        BinaryPrimitives.WriteUInt32LittleEndian(header[16..], 16);
        BinaryPrimitives.WriteUInt16LittleEndian(header[20..], 1);
        BinaryPrimitives.WriteUInt16LittleEndian(header[22..], 1);
        BinaryPrimitives.WriteUInt32LittleEndian(header[24..], AudioFormat.SampleRate);
        BinaryPrimitives.WriteUInt32LittleEndian(header[28..], AudioFormat.SampleRate * sizeof(short));
        BinaryPrimitives.WriteUInt16LittleEndian(header[32..], sizeof(short));
        BinaryPrimitives.WriteUInt16LittleEndian(header[34..], 16);
        "data"u8.CopyTo(header[36..]);
        try
        {
            _stream.Write(header);
        }
        catch
        {
            _stream.Dispose();
            File.Delete(path);
            throw;
        }
    }

    public string Path { get; }

    public long Frames => _dataBytes / sizeof(short);

    /// <exception cref="RecordingException">The block could not be written; earlier blocks are intact.</exception>
    public void Write(ReadOnlySpan<short> samples)
    {
        if (samples.IsEmpty)
        {
            return;
        }

        var bytes = MemoryMarshal.AsBytes(samples);
        if (_dataBytes + bytes.Length > MaxDataBytes)
        {
            throw new RecordingException(RecordingError.WriteFailed, "the WAV size limit was reached");
        }

        try
        {
            _stream.Position = HeaderBytes + _dataBytes;
            _stream.Write(bytes);
            _dataBytes += bytes.Length;
            PatchSizes();
        }
        catch (IOException ex)
        {
            Truncate();
            throw new RecordingException(ErrorFor(ex), ex.Message, ex);
        }
    }

    public static RecordingError ErrorFor(Exception exception) =>
        exception is IOException { HResult: LinuxNoSpace or WindowsDiskFull or WindowsHandleDiskFull }
            ? RecordingError.DiskFull
            : RecordingError.WriteFailed;

    public void Dispose()
    {
        try
        {
            if (_stream is FileStream file)
            {
                file.Flush(flushToDisk: true);
            }

            _stream.Dispose();
        }
        catch (IOException)
        {
        }
    }

    private void PatchSizes()
    {
        Span<byte> size = stackalloc byte[4];
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)(HeaderBytes - 8 + _dataBytes));
        _stream.Position = 4;
        _stream.Write(size);
        BinaryPrimitives.WriteUInt32LittleEndian(size, (uint)_dataBytes);
        _stream.Position = 40;
        _stream.Write(size);
    }

    /// <summary>Drops the bytes of a block that was written only partly.</summary>
    private void Truncate()
    {
        try
        {
            _stream.SetLength(HeaderBytes + _dataBytes);
            PatchSizes();
        }
        catch (IOException)
        {
        }
    }
}
