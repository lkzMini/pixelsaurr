using System.Diagnostics;
using Microsoft.ML.OnnxRuntime;
using Pixelsaurr.Core.Documents;
using SkiaSharp;

namespace Pixelsaurr.Imaging;

/// <summary>Tells the subject of a photo from its background.</summary>
public interface ISubjectFinder
{
    /// <summary>
    /// How much of each pixel belongs to the subject, 0–255. It takes several seconds: to be called in the background.
    /// Throws <see cref="SubjectException"/> when this computer cannot do it.
    /// </summary>
    byte[] Find(PixelBuffer picture, IProgress<double>? progress, CancellationToken cancellationToken);
}

/// <summary>Why the subject could not be looked for.</summary>
public enum SubjectProblem
{
    /// <summary>The model or the library that runs it are not with the app.</summary>
    Missing,
    LittleMemory,

    /// <summary>Nothing stands out from the rest.</summary>
    NotFound,
    Failed,
}

public sealed class SubjectException(SubjectProblem problem, Exception? cause = null) : Exception(problem.ToString(), cause)
{
    public SubjectProblem Problem => problem;
}

/// <summary>
/// Runs BiRefNet lite with ONNX Runtime on the processor. The model is loaded for each photo and let go at the end: it
/// takes 1.5 GB while it works, and nothing the rest of the time (docs/DECISIONS.md D-058).
/// </summary>
public sealed class SubjectFinder(string model, Func<long>? availableMemory = null) : ISubjectFinder
{
    /// <summary>The model sees the photo at this size, whatever its shape.</summary>
    internal const int Side = 1024;

    /// <summary>What it takes at its highest, and some more for the photo and the rest of the computer.</summary>
    private const long NeededMemory = 2L << 30;

    /// <summary>Of the whole time, how much goes in loading the model.</summary>
    private const double LoadShare = 0.3;

    private static readonly TimeSpan Tick = TimeSpan.FromMilliseconds(100);

    private static readonly float[] Mean = [0.485f, 0.456f, 0.406f];
    private static readonly float[] Deviation = [0.229f, 0.224f, 0.225f];

    /// <summary>How long each part took the last time; until then, a guess.</summary>
    private static TimeSpan _loading = TimeSpan.FromSeconds(4);
    private static TimeSpan _running = TimeSpan.FromSeconds(9);

    /// <summary>The model that ships with the app.</summary>
    public static string BundledModel { get; } = Path.Combine(AppContext.BaseDirectory, "models", "birefnet-lite.onnx");

    public static SubjectFinder Bundled { get; } = new(BundledModel);

    public byte[] Find(PixelBuffer picture, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        ArgumentNullException.ThrowIfNull(picture);
        if (!File.Exists(model))
        {
            throw new SubjectException(SubjectProblem.Missing);
        }

        if ((availableMemory ?? SystemMemory.Available)() < NeededMemory)
        {
            throw new SubjectException(SubjectProblem.LittleMemory);
        }

        try
        {
            var seen = SubjectMask.Shrink(picture, Side);
            var found = Run(seen, progress, cancellationToken);
            cancellationToken.ThrowIfCancellationRequested();
            var subject = SubjectMask.Enlarge(found, Side, picture.Width, picture.Height);
            return subject.AsSpan().ContainsAnyInRange((byte)128, (byte)255) ? subject : throw new SubjectException(SubjectProblem.NotFound);
        }
        catch (OnnxRuntimeException e) when (cancellationToken.IsCancellationRequested)
        {
            throw new OperationCanceledException("Cancelled while looking for the subject.", e, cancellationToken);
        }
        catch (Exception e) when (e is DllNotFoundException or TypeInitializationException or EntryPointNotFoundException or BadImageFormatException)
        {
            throw new SubjectException(SubjectProblem.Missing, e);
        }
        catch (Exception e) when (e is OutOfMemoryException || (e is OnnxRuntimeException && e.Message.Contains("alloc", StringComparison.OrdinalIgnoreCase)))
        {
            throw new SubjectException(SubjectProblem.LittleMemory, e);
        }
        catch (OnnxRuntimeException e)
        {
            throw new SubjectException(SubjectProblem.Failed, e);
        }
    }

    private float[] Run(PixelBuffer seen, IProgress<double>? progress, CancellationToken cancellationToken)
    {
        InferenceSession session;
        var clock = Stopwatch.StartNew();
        using (Report(progress, 0, LoadShare, _loading))
        {
            session = Load(cancellationToken);
        }

        using (session)
        {
            _loading = clock.Elapsed;
            clock.Restart();
            using var input = OrtValue.CreateTensorValueFromMemory(ToTensor(seen), [1, 3, Side, Side]);
            using var options = new RunOptions();
            using var stop = cancellationToken.Register(() => options.Terminate = true);
            using var ticking = Report(progress, LoadShare, 1, _running);
            using var output = session.Run(options, [session.InputNames[0]], [input], [session.OutputNames[0]]);
            _running = clock.Elapsed;
            return [.. output[0].GetTensorDataAsSpan<float>()];
        }
    }

    /// <summary>Loading cannot be stopped: when it is cancelled, it is left to end by itself and what it loaded is let go.</summary>
    private InferenceSession Load(CancellationToken cancellationToken)
    {
        var loading = Task.Run(() =>
        {
            if (!OnnxTelemetry.TurnOff())
            {
                throw new SubjectException(SubjectProblem.Failed);
            }

            OrtEnv.Instance().DisableTelemetryEvents();
            using var options = new SessionOptions
            {
                // They keep the memory for the next run, and there is none.
                EnableCpuMemArena = false,
                EnableMemoryPattern = false,
                LogSeverityLevel = OrtLoggingLevel.ORT_LOGGING_LEVEL_ERROR,
            };
            options.AddSessionConfigEntry("session.intra_op.allow_spinning", "0");
            return new InferenceSession(model, options);
        }, CancellationToken.None);
        try
        {
            return loading.WaitAsync(cancellationToken).GetAwaiter().GetResult();
        }
        catch (OperationCanceledException)
        {
            loading.ContinueWith(l => l.Result.Dispose(), CancellationToken.None, TaskContinuationOptions.OnlyOnRanToCompletion, TaskScheduler.Default);
            throw;
        }
    }

    /// <summary>ONNX Runtime does not say how far it has got: it is worked out from how long it took before.</summary>
    private static Timer? Report(IProgress<double>? progress, double from, double to, TimeSpan expected)
    {
        if (progress is null)
        {
            return null;
        }

        var clock = Stopwatch.StartNew();
        return new Timer(_ => progress.Report(from + ((to - from) * Expected(clock.Elapsed / expected))), null, TimeSpan.Zero, Tick);
    }

    /// <summary>Steady until near the end, and slower and slower if it takes longer than expected.</summary>
    internal static double Expected(double elapsed) => elapsed < 0.8 ? elapsed : 1 - (0.2 * Math.Exp((0.8 - elapsed) / 0.2));

    /// <summary>One plane for each of red, green and blue, as the model was trained.</summary>
    private static float[] ToTensor(PixelBuffer seen)
    {
        const int Plane = Side * Side;
        var tensor = new float[3 * Plane];
        for (var channel = 0; channel < 3; channel++)
        {
            for (var i = 0; i < Plane; i++)
            {
                tensor[(channel * Plane) + i] = ((seen.Pixels[(i * 4) + 2 - channel] / 255f) - Mean[channel]) / Deviation[channel];
            }
        }

        return tensor;
    }
}

/// <summary>Takes the photo to the size at which the model sees it, and what it answers back to the size of the photo.</summary>
internal static class SubjectMask
{
    /// <summary>Behind what is transparent, so that neither a white nor a black subject is lost.</summary>
    private static readonly SKColor Behind = new(128, 128, 128);

    /// <summary>Answers this near to none or to all are that.</summary>
    private const float Sure = 0.03f;

    public static PixelBuffer Shrink(PixelBuffer picture, int side)
    {
        var small = new PixelBuffer(side, side);
        using var source = new PinnedPixels(picture);
        using var image = source.CreateImage();
        using var target = new PinnedPixels(small);
        using var surface = target.CreateSurface();
        surface.Canvas.Clear(Behind);
        surface.Canvas.DrawImage(image, SKRect.Create(side, side), new SKSamplingOptions(SKFilterMode.Linear, SKMipmapMode.Linear));
        surface.Flush();
        return small;
    }

    /// <summary>
    /// Only made larger. Matching the edge with the details of the large photo (a guided filter) was tried, and it
    /// damaged the hair in front of leaves.
    /// </summary>
    public static byte[] Enlarge(float[] answer, int side, int width, int height)
    {
        var subject = Array.ConvertAll(answer, a => Math.Clamp(((1 / (1 + MathF.Exp(-a))) - Sure) / (1 - (2 * Sure)), 0, 1) * 255);
        var result = new byte[width * height];
        Parallel.For(0, height, y =>
        {
            var (row, down) = Place(y, height, side);
            for (var x = 0; x < width; x++)
            {
                var (column, right) = Place(x, width, side);
                result[(y * width) + x] = (byte)(Between(subject, (row * side) + column, side, right, down) + 0.5f);
            }
        });
        return result;
    }

    /// <summary>The pixel before that point of the small picture, and how far it is towards the next one.</summary>
    private static (int First, float Towards) Place(int i, int size, int side)
    {
        var at = Math.Clamp(((i + 0.5f) * side / size) - 0.5f, 0, side - 1.001f);
        return ((int)at, at - (int)at);
    }

    private static float Between(float[] values, int i, int side, float right, float down)
    {
        var upper = values[i] + ((values[i + 1] - values[i]) * right);
        var lower = values[i + side] + ((values[i + side + 1] - values[i + side]) * right);
        return upper + ((lower - upper) * down);
    }
}
