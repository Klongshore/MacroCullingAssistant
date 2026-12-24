using System.Buffers.Binary;

namespace MacroCull.Core.Tests.Helpers;

/// <summary>Hand-built Canon Exif blocks with known values, as an EOS R7 would write them.</summary>
internal static class CanonSample
{
    public const string Make = "Canon";
    public const string Model = "Canon EOS R7";
    public const string Lens = "RF100mm F2.8 L MACRO IS USM";
    public const string DateTimeOriginal = "2026:12:14 09:31:05";
    public const string SubSec = "45";

    public static readonly DateTime CaptureTime = new DateTime(2026, 12, 14, 9, 31, 5).AddMilliseconds(450);

    /// <summary>A complete Exif TIFF: IFD0 -> Exif IFD -> Canon maker note.</summary>
    public static byte[] ExifTiff(bool littleEndian, ushort flash = 0x10, int orientation = 6)
    {
        var w = new TiffWriter(littleEndian);
        var (mn, mnEnd) = WriteMakerNote(w);
        var exif = w.WriteIfd([.. ExifEntries(w, flash), TiffWriter.Pointer(0x927C, 7, (uint)(mnEnd - mn), mn)]);
        var ifd0 = w.WriteIfd(
        [
            w.Ascii(0x010F, Make),
            w.Ascii(0x0110, Model),
            w.Short(0x0112, (ushort)orientation),
            w.Long(0x8769, (uint)exif),
        ]);
        w.SetFirstIfd(ifd0);
        return w.ToArray();
    }

    /// <summary>CR3 CMT1: IFD0 only.</summary>
    public static byte[] Cmt1(bool littleEndian = true, int orientation = 8)
    {
        var w = new TiffWriter(littleEndian);
        w.SetFirstIfd(w.WriteIfd([w.Ascii(0x010F, Make), w.Ascii(0x0110, Model), w.Short(0x0112, (ushort)orientation)]));
        return w.ToArray();
    }

    /// <summary>CR3 CMT2: the Exif IFD as the first IFD.</summary>
    public static byte[] Cmt2(bool littleEndian = true, ushort flash = 0x01)
    {
        var w = new TiffWriter(littleEndian);
        w.SetFirstIfd(w.WriteIfd(ExifEntries(w, flash)));
        return w.ToArray();
    }

    /// <summary>CR3 CMT3: the Canon maker note IFD as the first IFD.</summary>
    public static byte[] Cmt3(bool littleEndian = true)
    {
        var w = new TiffWriter(littleEndian);
        var (mn, _) = WriteMakerNote(w);
        w.SetFirstIfd(mn);
        return w.ToArray();
    }

    /// <summary>Puts an APP1 Exif segment right after the SOI marker of a real JPEG.</summary>
    public static byte[] SpliceExif(byte[] jpeg, byte[] tiff)
    {
        var payload = new byte[6 + tiff.Length];
        "Exif\0\0"u8.CopyTo(payload);
        tiff.CopyTo(payload, 6);
        var segment = new byte[4 + payload.Length];
        segment[0] = 0xFF;
        segment[1] = 0xE1;
        BinaryPrimitives.WriteUInt16BigEndian(segment.AsSpan(2), (ushort)(payload.Length + 2));
        payload.CopyTo(segment, 4);
        return [.. jpeg.AsSpan(0, 2), .. segment, .. jpeg.AsSpan(2)];
    }

    private static List<TiffEntry> ExifEntries(TiffWriter w, ushort flash) =>
    [
        w.Rational(0x829A, 1, 200),
        w.Rational(0x829D, 8, 1),
        w.Short(0x8827, 100),
        w.Ascii(0x9003, DateTimeOriginal),
        w.Short(0x9209, flash),
        w.Rational(0x920A, 100, 1),
        w.Ascii(0x9291, SubSec),
        w.Ascii(0xA434, Lens),
    ];

    private static (int Offset, int End) WriteMakerNote(TiffWriter w)
    {
        var cameraSettings = new short[52];
        cameraSettings[0] = (short)(cameraSettings.Length * 2);
        cameraSettings[5] = 1;
        cameraSettings[50] = 1;
        var shotInfo = new short[34];
        shotInfo[0] = (short)(shotInfo.Length * 2);
        shotInfo[9] = 3;
        shotInfo[19] = 25;
        shotInfo[20] = 24;
        var offset = w.WriteIfd(
        [
            w.Int16Array(0x0001, cameraSettings),
            w.Int16Array(0x0004, shotInfo),
            w.Int32Array(0x4053, [32, 1, 30, 3, 0, 0, 0, 2]),
        ]);
        return (offset, w.Position);
    }
}
