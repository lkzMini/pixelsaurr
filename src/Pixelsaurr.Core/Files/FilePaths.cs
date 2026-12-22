namespace Pixelsaurr.Core.Files;

/// <summary>Compares paths the way the system does: Windows ignores upper and lower case.</summary>
public static class FilePaths
{
    public static StringComparer Comparer => OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal;

    public static bool AreSame(string? first, string? second) => first is not null && Comparer.Equals(first, second);
}
