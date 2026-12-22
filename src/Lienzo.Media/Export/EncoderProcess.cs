using System.Diagnostics;
using System.Globalization;

namespace Lienzo.Media.Export;

/// <summary>One run of ffmpeg fed through its standard input. Disposing it before <see cref="FinishAsync"/> ends kills it.</summary>
internal sealed class EncoderProcess : IAsyncDisposable
{
    private const int ErrorLinesKept = 20;

    private readonly Process _process;
    private readonly Queue<string> _errors = new();
    private readonly Task _readers;

    /// <param name="onFrame">Called with the number of pictures already compressed, as <c>-progress pipe:1</c> tells it.</param>
    public EncoderProcess(string ffmpeg, IEnumerable<string> arguments, Action<long>? onFrame = null)
    {
        var start = new ProcessStartInfo(ffmpeg, ["-hide_banner", "-nostdin", "-loglevel", "error", .. arguments])
        {
            RedirectStandardInput = true,
            RedirectStandardOutput = true,
            RedirectStandardError = true,
            UseShellExecute = false,
            CreateNoWindow = true,
        };
        try
        {
            _process = Process.Start(start) ?? throw new ExportException(ExportError.FfmpegMissing, ffmpeg);
        }
        catch (System.ComponentModel.Win32Exception ex)
        {
            throw new ExportException(ExportError.FfmpegMissing, $"{ffmpeg}: {ex.Message}", ex);
        }

        try
        {
            // Editing goes on while it works.
            _process.PriorityClass = ProcessPriorityClass.BelowNormal;
        }
        catch (Exception ex) when (ex is InvalidOperationException or System.ComponentModel.Win32Exception)
        {
            // It already ended, which the exit code will explain, or the system does not allow it.
        }

        _readers = Task.WhenAll(ReadErrorsAsync(), ReadProgressAsync(onFrame));
    }

    private string Errors
    {
        get
        {
            lock (_errors)
            {
                return string.Join(Environment.NewLine, _errors);
            }
        }
    }

    public async Task WriteAsync(ReadOnlyMemory<byte> data, CancellationToken cancellationToken)
    {
        try
        {
            await _process.StandardInput.BaseStream.WriteAsync(data, cancellationToken).ConfigureAwait(false);
        }
        catch (IOException)
        {
            // It closed its end: what it said before dying is worth more than "broken pipe".
            await WaitAsync(cancellationToken).ConfigureAwait(false);
            throw Failure();
        }
    }

    /// <summary>Tells it that there is no more, and waits for the file to be complete.</summary>
    public async Task FinishAsync(CancellationToken cancellationToken)
    {
        try
        {
            _process.StandardInput.Close();
        }
        catch (IOException)
        {
            // It ended first; the exit code says how.
        }

        await WaitAsync(cancellationToken).ConfigureAwait(false);
        if (_process.ExitCode != 0)
        {
            throw Failure();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (!_process.HasExited)
        {
            _process.Kill(entireProcessTree: true);
            await _process.WaitForExitAsync().ConfigureAwait(false);
        }

        await _readers.ConfigureAwait(false);
        _process.Dispose();
    }

    private async Task WaitAsync(CancellationToken cancellationToken)
    {
        await _process.WaitForExitAsync(cancellationToken).ConfigureAwait(false);
        await _readers.WaitAsync(cancellationToken).ConfigureAwait(false);
    }

    private ExportException Failure()
    {
        var errors = Errors;
        var full = errors.Contains("No space left on device", StringComparison.OrdinalIgnoreCase)
            || errors.Contains("not enough space", StringComparison.OrdinalIgnoreCase);
        return new ExportException(full ? ExportError.DiskFull : ExportError.EncodingFailed, $"exit code {_process.ExitCode}: {errors}");
    }

    private async Task ReadErrorsAsync()
    {
        while (await _process.StandardError.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            lock (_errors)
            {
                _errors.Enqueue(line);
                if (_errors.Count > ErrorLinesKept)
                {
                    _errors.Dequeue();
                }
            }
        }
    }

    private async Task ReadProgressAsync(Action<long>? onFrame)
    {
        while (await _process.StandardOutput.ReadLineAsync().ConfigureAwait(false) is { } line)
        {
            if (line.StartsWith("frame=", StringComparison.Ordinal)
                && long.TryParse(line.AsSpan(6), NumberStyles.Integer, CultureInfo.InvariantCulture, out var frame))
            {
                onFrame?.Invoke(frame);
            }
        }
    }
}
