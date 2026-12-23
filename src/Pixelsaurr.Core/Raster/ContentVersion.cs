namespace Pixelsaurr.Core.Raster;

/// <summary>
/// Numbers for what a buffer has: the same number means the same content, so what was made from it can be used again.
/// Undoing a change gives back the number from before.
/// </summary>
internal static class ContentVersion
{
    private static long _last;

    public static long Next() => Interlocked.Increment(ref _last);
}
