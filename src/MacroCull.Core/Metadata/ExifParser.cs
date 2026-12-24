using System.Globalization;

namespace MacroCull.Core.Metadata;

/// <summary>Turns Exif IFDs and Canon maker notes into <see cref="PhotoMetadata"/>.</summary>
internal static class ExifParser
{
    // IFD0
    private const ushort TagWidth = 0x0100;
    private const ushort TagHeight = 0x0101;
    private const ushort TagMake = 0x010F;
    private const ushort TagModel = 0x0110;
    private const ushort TagOrientation = 0x0112;
    private const ushort TagDateTime = 0x0132;
    private const ushort TagExifPointer = 0x8769;

    // Exif IFD
    private const ushort TagExposureTime = 0x829A;
    private const ushort TagFNumber = 0x829D;
    private const ushort TagIso = 0x8827;
    private const ushort TagDateTimeOriginal = 0x9003;
    private const ushort TagFlash = 0x9209;
    private const ushort TagFocalLength = 0x920A;
    private const ushort TagMakerNote = 0x927C;
    private const ushort TagSubSecOriginal = 0x9291;
    private const ushort TagPixelX = 0xA002;
    private const ushort TagPixelY = 0xA003;
    private const ushort TagLensModel = 0xA434;

    // Canon maker note
    private const ushort CanonCameraSettings = 0x0001;
    private const ushort CanonShotInfo = 0x0004;
    private const ushort CanonLensModel = 0x0095;
    private const ushort CanonFocusBracketingInfo = 0x4053;

    /// <summary>Applies IFD0 (camera, orientation, size) from a TIFF block, following the Exif pointer if present.</summary>
    public static PhotoMetadata ApplyIfd0(PhotoMetadata m, TiffReader tiff)
    {
        var ifd0 = tiff.ReadIfd(tiff.FirstIfdOffset);
        m = m with
        {
            Make = Str(tiff, ifd0, TagMake) ?? m.Make,
            Model = Str(tiff, ifd0, TagModel) ?? m.Model,
            Orientation = Int(tiff, ifd0, TagOrientation) is { } o and >= 1 and <= 8 ? (int)o : m.Orientation,
            Width = Int(tiff, ifd0, TagWidth) is { } w ? (int)w : m.Width,
            Height = Int(tiff, ifd0, TagHeight) is { } h ? (int)h : m.Height,
        };

        if (m.CaptureTime is null && Str(tiff, ifd0, TagDateTime) is { } dt)
        {
            m = m with { CaptureTime = ParseDate(dt, null) };
        }

        if (ifd0.TryGetValue(TagExifPointer, out var ptr) && tiff.GetInteger(ptr) is { } rel)
        {
            var exifOffset = tiff.ToAbsolute((uint)rel);
            if (exifOffset >= 0)
            {
                m = ApplyExifIfd(m, tiff, exifOffset);
            }
        }

        return m;
    }

    /// <summary>Applies an Exif sub-IFD (capture time, exposure, flash, lens, maker note).</summary>
    public static PhotoMetadata ApplyExifIfd(PhotoMetadata m, TiffReader tiff, int ifdOffset)
    {
        var exif = tiff.ReadIfd(ifdOffset);
        var fired = Int(tiff, exif, TagFlash);
        var original = Str(tiff, exif, TagDateTimeOriginal);
        m = m with
        {
            ExposureTime = Rat(tiff, exif, TagExposureTime) ?? m.ExposureTime,
            FNumber = Rat(tiff, exif, TagFNumber) ?? m.FNumber,
            Iso = Int(tiff, exif, TagIso) is { } iso and > 0 ? (int)iso : m.Iso,
            FocalLength = Rat(tiff, exif, TagFocalLength) ?? m.FocalLength,
            FlashFired = fired is { } f ? (f & 1) == 1 : m.FlashFired,
            Lens = Str(tiff, exif, TagLensModel) ?? m.Lens,
            Width = Int(tiff, exif, TagPixelX) is { } w and > 0 ? (int)w : m.Width,
            Height = Int(tiff, exif, TagPixelY) is { } h and > 0 ? (int)h : m.Height,
        };

        if (original is not null)
        {
            m = m with { CaptureTime = ParseDate(original, Str(tiff, exif, TagSubSecOriginal)) ?? m.CaptureTime };
        }

        if (exif.TryGetValue(TagMakerNote, out var note) && IsCanon(m.Make))
        {
            // Canon maker notes are a plain IFD whose offsets are relative to the enclosing TIFF header.
            m = ApplyCanonMakerNote(m, tiff, note.DataOffset);
        }

        return m;
    }

    /// <summary>Applies the Canon maker note IFD found at an absolute offset.</summary>
    public static PhotoMetadata ApplyCanonMakerNote(PhotoMetadata m, TiffReader tiff, int ifdOffset)
    {
        var mn = tiff.ReadIfd(ifdOffset);
        if (mn.TryGetValue(CanonCameraSettings, out var cs))
        {
            var a = tiff.GetInt16Array(cs);
            if (a.Length > 5)
            {
                m = m with { ContinuousDrive = a[5] != 0 };
            }

            if (a.Length > 50 && a[50] is 0 or 1)
            {
                m = m with { FocusBracketing = a[50] == 1 };
            }
        }

        if (mn.TryGetValue(CanonShotInfo, out var si))
        {
            var a = tiff.GetInt16Array(si);
            if (a.Length > 9 && a[9] >= 0)
            {
                m = m with { SequenceNumber = a[9] };
            }

            if (a.Length > 20)
            {
                var upper = (ushort)a[19];
                var lower = (ushort)a[20];
                if (upper != 0)
                {
                    m = m with
                    {
                        FocusDistanceUpper = upper == ushort.MaxValue ? null : upper / 100.0,
                        FocusDistanceLower = lower is 0 or ushort.MaxValue ? null : lower / 100.0,
                    };
                }
            }
        }

        if (mn.TryGetValue(CanonFocusBracketingInfo, out var fb))
        {
            var a = tiff.GetInt32Array(fb);
            if (a.Length > 3)
            {
                m = m with
                {
                    FocusBracketing = a[1] == 1 || (m.FocusBracketing ?? false),
                    FocusBracketingImageCount = a[1] == 1 && a[2] > 0 ? a[2] : m.FocusBracketingImageCount,
                    FocusBracketingIncrement = a[1] == 1 && a[3] > 0 ? a[3] : m.FocusBracketingIncrement,
                };
            }
        }

        if (m.Lens is null && Str(tiff, mn, CanonLensModel) is { } lens)
        {
            m = m with { Lens = lens };
        }

        return m;
    }

    /// <summary>Parses "yyyy:MM:dd HH:mm:ss" plus an optional sub-second string ("45" = 0.45 s).</summary>
    public static DateTime? ParseDate(string value, string? subSec)
    {
        if (!DateTime.TryParseExact(value.Trim(), "yyyy:MM:dd HH:mm:ss", CultureInfo.InvariantCulture, DateTimeStyles.None, out var dt))
        {
            return null;
        }

        if (!string.IsNullOrWhiteSpace(subSec))
        {
            var digits = new string(subSec.Trim().TakeWhile(char.IsDigit).ToArray());
            if (digits.Length > 0 && double.TryParse("0." + digits, NumberStyles.Float, CultureInfo.InvariantCulture, out var frac))
            {
                dt = dt.AddTicks((long)Math.Round(frac * TimeSpan.TicksPerSecond));
            }
        }

        return dt;
    }

    private static bool IsCanon(string? make) => make is null || make.Contains("canon", StringComparison.OrdinalIgnoreCase);

    private static string? Str(TiffReader t, Dictionary<ushort, IfdEntry> ifd, ushort tag) =>
        ifd.TryGetValue(tag, out var e) ? t.GetString(e) : null;

    private static long? Int(TiffReader t, Dictionary<ushort, IfdEntry> ifd, ushort tag) =>
        ifd.TryGetValue(tag, out var e) ? t.GetInteger(e) : null;

    private static double? Rat(TiffReader t, Dictionary<ushort, IfdEntry> ifd, ushort tag) =>
        ifd.TryGetValue(tag, out var e) ? t.GetRational(e) : null;
}
