namespace Pixelsaurr.App.Services;

public static class DeviceNames
{
    private const string Prefix = "OpenAL Soft on ";

    /// <summary>The name to show for an audio device: OpenAL Soft puts its own name before the real one.</summary>
    public static string Display(string device) => device?.StartsWith(Prefix, StringComparison.Ordinal) == true ? device[Prefix.Length..] : device ?? string.Empty;
}
