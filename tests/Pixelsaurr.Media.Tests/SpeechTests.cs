using System.Net;
using System.Security.Cryptography;
using Pixelsaurr.Media.Speech;

namespace Pixelsaurr.Media.Tests;

public sealed class SpeechTests
{
    private sealed class Server(byte[] content) : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(content) });
    }

    [Fact]
    public async Task A_model_is_kept_only_when_it_is_the_expected_file()
    {
        var folder = Directory.CreateTempSubdirectory("pixelsaurr-model-").FullName;
        try
        {
            byte[] content = [1, 2, 3, 4];
            var model = new SpeechModel("t", "t.bin", content.Length, Convert.ToHexStringLower(SHA256.HashData(content)));
            using var wrong = new Server([9, 9, 9, 9]);
            using var right = new Server(content);

            await Assert.ThrowsAsync<InvalidDataException>(() => model.DownloadAsync(folder, null, default, wrong));
            Assert.Empty(Directory.GetFiles(folder));
            Assert.False(model.IsIn(folder));

            await model.DownloadAsync(folder, null, default, right);
            Assert.True(model.IsIn(folder));
            Assert.Single(Directory.GetFiles(folder));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    [Fact]
    public void The_speech_library_loads() => Assert.NotEmpty(WhisperSpeechToText.LoadLibrary());

    [Fact]
    public void A_long_line_is_broken_near_its_middle()
    {
        Assert.Equal("short", SpeechAudio.Wrap("short"));
        Assert.Equal("a second line that is quite long\nand has to be shown on two rows", SpeechAudio.Wrap("a second line that is quite long and has to be shown on two rows"));
    }
}
