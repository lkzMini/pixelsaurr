using System.Net.Http.Headers;
using System.Security.Cryptography;

namespace Pixelsaurr.Media.Speech;

/// <summary>
/// A Whisper model in the format of whisper.cpp (MIT, converted from OpenAI's, also MIT). It is downloaded once, from a
/// fixed revision, and checked against its hash.
/// </summary>
public sealed record SpeechModel(string Id, string FileName, long Bytes, string Sha256)
{
    private const string Repository = "https://huggingface.co/ggerganov/whisper.cpp/resolve/5359861c739e955e79d9a303bcbc70fb988958b1/";

    public static SpeechModel Base { get; } = new("base", "ggml-base.bin", 147_951_465, "60ed5bc3dd14eea856493d334349b405782ddcaf0028d4b5df4088345fba2efe");

    public static SpeechModel Small { get; } = new("small", "ggml-small-q5_1.bin", 190_085_487, "ae85e4a935d7a567bd102fe55afc16bb595bdb618e11b2fc7591bc08120411bb");

    public static IReadOnlyList<SpeechModel> All { get; } = [Base, Small];

    public Uri Url => new(Repository + FileName);

    public bool IsIn(string directory)
    {
        var file = new FileInfo(Path.Combine(directory, FileName));
        return file.Exists && file.Length == Bytes;
    }

    /// <summary>Downloads to a temporary file and only keeps it when it is the expected one.</summary>
    public async Task DownloadAsync(string directory, IProgress<double>? progress, CancellationToken cancellationToken, HttpMessageHandler? handler = null)
    {
        Directory.CreateDirectory(directory);
        var target = Path.Combine(directory, FileName);
        var partial = target + ".part";
        try
        {
            using var client = handler is null ? new HttpClient() : new HttpClient(handler, disposeHandler: false);
            client.Timeout = Timeout.InfiniteTimeSpan;
            client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("Pixelsaurr", "1"));
            using var response = await client.GetAsync(Url, HttpCompletionOption.ResponseHeadersRead, cancellationToken).ConfigureAwait(false);
            response.EnsureSuccessStatusCode();
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var source = await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false);
            var file = File.Create(partial);
            await using (source.ConfigureAwait(false))
            await using (file.ConfigureAwait(false))
            {
                var buffer = new byte[1 << 17];
                long done = 0;
                int read;
                while ((read = await source.ReadAsync(buffer, cancellationToken).ConfigureAwait(false)) > 0)
                {
                    await file.WriteAsync(buffer.AsMemory(0, read), cancellationToken).ConfigureAwait(false);
                    hash.AppendData(buffer, 0, read);
                    done += read;
                    progress?.Report(Math.Min(1, done / (double)Bytes));
                }
            }

            if (!Convert.ToHexStringLower(hash.GetHashAndReset()).Equals(Sha256, StringComparison.Ordinal))
            {
                throw new InvalidDataException($"The download of {FileName} is not the expected file.");
            }

            File.Move(partial, target, overwrite: true);
        }
        finally
        {
            File.Delete(partial);
        }
    }
}
