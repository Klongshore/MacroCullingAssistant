using System.Globalization;

namespace MacroCull.Core.Metadata;

/// <summary>What the app knows about one photo from its Exif and Canon maker notes.</summary>
public sealed record PhotoMetadata
{
    public static readonly PhotoMetadata Empty = new();

    /// <summary>Camera clock time of capture (no time zone), including sub-seconds when recorded.</summary>
    public DateTime? CaptureTime { get; init; }

    public string? Make { get; init; }

    public string? Model { get; init; }

    public string? Lens { get; init; }

    /// <summary>Exif orientation 1-8 (1 = as stored).</summary>
    public int Orientation { get; init; } = 1;

    /// <summary>Shutter time in seconds.</summary>
    public double? ExposureTime { get; init; }

    public double? FNumber { get; init; }

    public int? Iso { get; init; }

    public double? FocalLength { get; init; }

    /// <summary>True when the Exif Flash tag says the flash fired.</summary>
    public bool? FlashFired { get; init; }

    public int? Width { get; init; }

    public int? Height { get; init; }

    /// <summary>Canon: shot number within a continuous burst (0 when not in a burst, model dependent).</summary>
    public int? SequenceNumber { get; init; }

    /// <summary>Canon: upper focus distance in metres (null when not recorded or infinity).</summary>
    public double? FocusDistanceUpper { get; init; }

    /// <summary>Canon: lower focus distance in metres.</summary>
    public double? FocusDistanceLower { get; init; }

    /// <summary>Canon: drive mode was continuous (any speed).</summary>
    public bool? ContinuousDrive { get; init; }

    /// <summary>Canon: in-camera focus bracketing was on for this shot.</summary>
    public bool? FocusBracketing { get; init; }

    public int? FocusBracketingImageCount { get; init; }

    public int? FocusBracketingIncrement { get; init; }

    /// <summary>Short exposure summary such as "100mm f/8 1/200s ISO 100 flash".</summary>
    public string ExposureSummary
    {
        get
        {
            var parts = new List<string>();
            if (FocalLength is { } fl)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"{fl:0.#}mm"));
            }

            if (FNumber is { } f)
            {
                parts.Add(string.Create(CultureInfo.InvariantCulture, $"f/{f:0.#}"));
            }

            if (ExposureTime is { } t)
            {
                parts.Add(FormatShutter(t));
            }

            if (Iso is { } iso)
            {
                parts.Add($"ISO {iso}");
            }

            if (FlashFired == true)
            {
                parts.Add("flash");
            }

            return string.Join(' ', parts);
        }
    }

    public static string FormatShutter(double seconds)
    {
        if (seconds <= 0)
        {
            return "?";
        }

        if (seconds >= 0.3)
        {
            return string.Create(CultureInfo.InvariantCulture, $"{seconds:0.#}s");
        }

        return string.Create(CultureInfo.InvariantCulture, $"1/{Math.Round(1 / seconds):0}s");
    }

    /// <summary>True when shutter, aperture and ISO match (used to tell a deliberate sequence from a mix).</summary>
    public bool SameExposureSettings(PhotoMetadata other) =>
        Near(ExposureTime, other.ExposureTime, 0.02) && Near(FNumber, other.FNumber, 0.02) && Iso == other.Iso;

    private static bool Near(double? a, double? b, double relative)
    {
        if (a is null || b is null)
        {
            return a is null && b is null;
        }

        return Math.Abs(a.Value - b.Value) <= relative * Math.Max(Math.Abs(a.Value), Math.Abs(b.Value));
    }
}
