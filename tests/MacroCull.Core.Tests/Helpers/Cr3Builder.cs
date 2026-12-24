using System.Buffers.Binary;
using System.Text;

namespace MacroCull.Core.Tests.Helpers;

/// <summary>Builds a synthetic Canon CR3 (ISO base media) file with the boxes Cr3Reader looks for.</summary>
internal static class Cr3Builder
{
    public static readonly Guid CanonMoovUuid = new("85c0b687-820f-11e0-8111-f4ce462b6a48");
    public static readonly Guid CanonPreviewUuid = new("eaf42b5e-1c98-4b88-b9fb-b7dc406e4d16");

    public sealed record Layout(byte[] File, long FullJpegOffset, long PreviewJpegOffset);

    /// <summary>
    /// ftyp, moov (Canon uuid with CMT1-3, a JPEG track and a non-JPEG track), the PRVW uuid, then mdat holding
    /// the non-JPEG sample followed by the full JPEG. The non-JPEG sample is larger so it is considered first.
    /// </summary>
    public static Layout Build(byte[] fullJpeg, byte[] previewJpeg, int orientation = 8)
    {
        var other = Enumerable.Repeat((byte)0x11, fullJpeg.Length + 1000).ToArray();
        var ftyp = Box("ftyp", "crx "u8.ToArray(), U32(1), "crx "u8.ToArray(), "isom"u8.ToArray());
        var prvw = UuidBox(CanonPreviewUuid, new byte[8], Box("PRVW", new byte[4], new byte[2], U16(160), U16(120), new byte[2], U32((uint)previewJpeg.Length), previewJpeg));

        // Sizes do not depend on the offsets, so build once to measure, then again with the real offsets.
        var moovSize = Moov(orientation, 0, other.Length, 0, fullJpeg.Length).Length;
        var mdatPayload = (long)ftyp.Length + moovSize + prvw.Length + 8;
        var otherOffset = mdatPayload;
        var jpegOffset = mdatPayload + other.Length;
        var moov = Moov(orientation, otherOffset, other.Length, jpegOffset, fullJpeg.Length);
        var mdat = Box("mdat", other, fullJpeg);
        var file = Concat(ftyp, moov, prvw, mdat);
        var previewOffset = ftyp.Length + moov.Length + 8 + 16 + 8 + 8 + 16;
        return new Layout(file, jpegOffset, previewOffset);
    }

    public static byte[] Box(string type, params byte[][] parts)
    {
        var payload = Concat(parts);
        return Concat(U32((uint)(payload.Length + 8)), Encoding.ASCII.GetBytes(type), payload);
    }

    public static byte[] UuidBox(Guid uuid, params byte[][] parts) => Box("uuid", [uuid.ToByteArray(bigEndian: true), .. parts]);

    public static byte[] Concat(params byte[][] parts) => parts.SelectMany(p => p).ToArray();

    public static byte[] U16(ushort v)
    {
        var b = new byte[2];
        BinaryPrimitives.WriteUInt16BigEndian(b, v);
        return b;
    }

    public static byte[] U32(uint v)
    {
        var b = new byte[4];
        BinaryPrimitives.WriteUInt32BigEndian(b, v);
        return b;
    }

    public static byte[] U64(ulong v)
    {
        var b = new byte[8];
        BinaryPrimitives.WriteUInt64BigEndian(b, v);
        return b;
    }

    private static byte[] Moov(int orientation, long otherOffset, int otherLength, long jpegOffset, int jpegLength) => Box(
        "moov",
        UuidBox(CanonMoovUuid,
            Box("CMT1", CanonSample.Cmt1(orientation: orientation)),
            Box("CMT2", CanonSample.Cmt2()),
            Box("CMT3", CanonSample.Cmt3())),
        Trak(otherOffset, otherLength),
        Trak(jpegOffset, jpegLength));

    private static byte[] Trak(long offset, int length) => Box(
        "trak",
        Box("mdia", Box("minf", Box("stbl",
            Box("stsz", new byte[4], U32(0), U32(1), U32((uint)length)),
            Box("co64", new byte[4], U32(1), U64((ulong)offset))))));
}
