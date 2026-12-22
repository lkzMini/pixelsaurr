namespace Pixelsaurr.Core.Documents;

/// <summary>
/// The sound improvements of an audio track. They are applied while playing (and exporting): the files are never changed.
/// </summary>
public sealed record AudioEnhancement
{
    public const double MaxToneDecibels = 12;
    public const double MinTargetDecibels = -24;
    public const double MaxTargetDecibels = -12;

    public static AudioEnhancement Off { get; } = new();

    /// <summary>What "Improve voice" sets: every effect on, with moderate values.</summary>
    public static AudioEnhancement Voice { get; } = new()
    {
        ReducesNoise = true,
        Equalizes = true,
        Bass = -4,
        Mid = 1,
        Treble = 4,
        Compresses = true,
        Normalizes = true,
    };

    public bool ReducesNoise { get; init; }

    /// <summary>0 = gentle, 1 = as much as possible.</summary>
    public double NoiseAmount { get; init; } = 0.5;

    public bool Equalizes { get; init; }

    public double Bass { get; init; }

    public double Mid { get; init; }

    public double Treble { get; init; }

    public bool Compresses { get; init; }

    public double CompressionAmount { get; init; } = 0.5;

    public bool Normalizes { get; init; }

    /// <summary>Loudness the speech is brought to, in decibels below full scale.</summary>
    public double TargetDecibels { get; init; } = -16;

    public bool IsActive => ReducesNoise || Equalizes || Compresses || Normalizes;

    /// <summary>The same settings with every value inside its range, for files edited by hand.</summary>
    public AudioEnhancement Clamped() => this with
    {
        NoiseAmount = Math.Clamp(NoiseAmount, 0, 1),
        Bass = Math.Clamp(Bass, -MaxToneDecibels, MaxToneDecibels),
        Mid = Math.Clamp(Mid, -MaxToneDecibels, MaxToneDecibels),
        Treble = Math.Clamp(Treble, -MaxToneDecibels, MaxToneDecibels),
        CompressionAmount = Math.Clamp(CompressionAmount, 0, 1),
        TargetDecibels = Math.Clamp(TargetDecibels, MinTargetDecibels, MaxTargetDecibels),
    };
}
