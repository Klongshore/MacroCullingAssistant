using System.Buffers.Binary;

namespace MacroCull.Core.Metadata;

/// <summary>
/// Reads Canon CR3 files (ISO base media container). Finds the Exif/maker-note blocks (CMT1-CMT3 inside the
/// Canon uuid box in moov), the full-size JPEG preview (the JPEG track's first sample) and the smaller PRVW preview.
/// The raw sensor data is never decoded.
/// </summary>
public sealed class Cr3Reader
{
    private static readonly Guid CanonMoovUuid = new("85c0b687-820f-11e0-8111-f4ce462b6a48");
    private static readonly Guid CanonPreviewUuid = new("eaf42b5e-1c98-4b88-b9fb-b7dc406e4d16");

    private const int MaxMoovSize = 64 * 1024 * 1024;
    private const int MaxJpegSize = 128 * 1024 * 1024;

    private Cr3Reader()
    {
    }

    public PhotoMetadata Metadata { get; private set; } = PhotoMetadata.Empty;

    /// <summary>Offset and length of the full-size JPEG preview in the file, if found.</summary>
    public (long Offset, int Length)? FullJpeg { get; private set; }

    /// <summary>Offset and length of the medium (about 1620 px) PRVW JPEG, if found.</summary>
    public (long Offset, int Length)? PreviewJpeg { get; private set; }

    public static bool LooksLikeCr3(Stream stream)
    {
        Span<byte> head = stackalloc byte[12];
        stream.Position = 0;
        if (stream.ReadAtLeast(head, 12, throwOnEndOfStream: false) < 12)
        {
            return false;
        }

        return head[4..8].SequenceEqual("ftyp"u8) && head[8..12].SequenceEqual("crx "u8);
    }

    /// <summary>Reads the container structure. Returns null when the stream is not a CR3 file.</summary>
    public static Cr3Reader? Read(Stream stream)
    {
        if (!stream.CanSeek || !LooksLikeCr3(stream))
        {
            return null;
        }

        var reader = new Cr3Reader();
        var length = stream.Length;
        long pos = 0;
        while (pos + 8 <= length)
        {
            if (!TryReadHeader(stream, pos, length, out var box))
            {
                break;
            }

            if (box.Type == "moov" && box.Size <= MaxMoovSize)
            {
                var moov = ReadBytes(stream, box.PayloadStart, (int)(box.End - box.PayloadStart));
                reader.ParseMoov(moov, stream);
            }
            else if (box.Type == "uuid" && box.Uuid == CanonPreviewUuid)
            {
                reader.FindPrvw(stream, box);
            }

            pos = box.End;
        }

        return reader;
    }

    public static byte[] ReadRange(Stream stream, (long Offset, int Length) range) => ReadBytes(stream, range.Offset, range.Length);

    private void ParseMoov(byte[] moov, Stream stream)
    {
        var jpegCandidates = new List<(long Offset, int Length)>();
        foreach (var box in Children(moov, 0, moov.Length))
        {
            if (box.Type == "uuid" && box.Uuid == CanonMoovUuid)
            {
                ParseCanonBox(moov, box);
            }
            else if (box.Type == "trak" && FirstSample(moov, box) is { } sample)
            {
                jpegCandidates.Add(sample);
            }
        }

        foreach (var c in jpegCandidates.OrderByDescending(c => c.Length))
        {
            if (c.Length is > 3 and <= MaxJpegSize && c.Offset + c.Length <= stream.Length && StartsWithJpeg(stream, c.Offset))
            {
                FullJpeg = c;
                break;
            }
        }
    }

    private void ParseCanonBox(byte[] data, Box canon)
    {
        var m = Metadata;
        TiffReader? cmt3 = null;
        foreach (var child in Children(data, canon.PayloadStart, canon.End))
        {
            var block = data.AsSpan((int)child.PayloadStart, (int)(child.End - child.PayloadStart)).ToArray();
            var tiff = TiffReader.Open(block);
            if (tiff is null)
            {
                continue;
            }

            switch (child.Type)
            {
                case "CMT1":
                    m = ExifParser.ApplyIfd0(m, tiff);
                    break;
                case "CMT2":
                    m = ExifParser.ApplyExifIfd(m, tiff, tiff.FirstIfdOffset);
                    break;
                case "CMT3":
                    cmt3 = tiff;
                    break;
            }
        }

        // Apply the maker note last so Make is known and Exif values are already in place.
        if (cmt3 is not null)
        {
            m = ExifParser.ApplyCanonMakerNote(m, cmt3, cmt3.FirstIfdOffset);
        }

        Metadata = m;
    }

    /// <summary>The first sample's file offset and size of a track (trak/mdia/minf/stbl: stsz + co64/stco).</summary>
    private static (long Offset, int Length)? FirstSample(byte[] data, Box trak)
    {
        var stbl = Descend(data, trak, "mdia", "minf", "stbl");
        if (stbl is null)
        {
            return null;
        }

        long? offset = null;
        int? size = null;
        foreach (var b in Children(data, stbl.Value.PayloadStart, stbl.Value.End))
        {
            var p = (int)b.PayloadStart;
            switch (b.Type)
            {
                case "stsz" when b.End - p >= 12:
                {
                    var fixedSize = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(p + 4));
                    var count = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(p + 8));
                    if (fixedSize != 0)
                    {
                        size = (int)Math.Min(fixedSize, int.MaxValue);
                    }
                    else if (count > 0 && b.End - p >= 16)
                    {
                        size = (int)Math.Min(BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(p + 12)), int.MaxValue);
                    }

                    break;
                }

                case "co64" when b.End - p >= 16:
                    if (BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(p + 4)) > 0)
                    {
                        offset = (long)Math.Min(BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan(p + 8)), long.MaxValue);
                    }

                    break;
                case "stco" when b.End - p >= 12:
                    if (BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(p + 4)) > 0)
                    {
                        offset = BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan(p + 8));
                    }

                    break;
            }
        }

        return offset is { } o && size is { } s ? (o, s) : null;
    }

    private void FindPrvw(Stream stream, Box uuidBox)
    {
        // The preview uuid holds 8 bytes of header, then a PRVW box: 4 unknown, 2 unknown, 2 width, 2 height,
        // 2 unknown, 4 JPEG length, then the JPEG.
        var start = uuidBox.PayloadStart + 8;
        if (!TryReadHeader(stream, start, uuidBox.End, out var prvw) || prvw.Type != "PRVW")
        {
            return;
        }

        var head = ReadBytes(stream, prvw.PayloadStart, (int)Math.Min(16, prvw.End - prvw.PayloadStart));
        if (head.Length < 16)
        {
            return;
        }

        var jpegLength = BinaryPrimitives.ReadUInt32BigEndian(head.AsSpan(12));
        var jpegStart = prvw.PayloadStart + 16;
        if (jpegLength > 3 && jpegStart + jpegLength <= prvw.End && StartsWithJpeg(stream, jpegStart))
        {
            PreviewJpeg = (jpegStart, (int)jpegLength);
            return;
        }

        // Layout differs from what we expect: fall back to the first JPEG start marker near the top of the box.
        var probe = ReadBytes(stream, prvw.PayloadStart, (int)Math.Min(64, prvw.End - prvw.PayloadStart));
        for (var i = 0; i + 2 < probe.Length; i++)
        {
            if (probe[i] == 0xFF && probe[i + 1] == 0xD8 && probe[i + 2] == 0xFF)
            {
                var s = prvw.PayloadStart + i;
                PreviewJpeg = (s, (int)Math.Min(prvw.End - s, MaxJpegSize));
                return;
            }
        }
    }

    private static bool StartsWithJpeg(Stream stream, long offset)
    {
        var b = ReadBytes(stream, offset, 3);
        return b.Length == 3 && b[0] == 0xFF && b[1] == 0xD8 && b[2] == 0xFF;
    }

    private static Box? Descend(byte[] data, Box box, params string[] path)
    {
        var current = box;
        foreach (var name in path)
        {
            Box? next = null;
            foreach (var c in Children(data, current.PayloadStart, current.End))
            {
                if (c.Type == name)
                {
                    next = c;
                    break;
                }
            }

            if (next is null)
            {
                return null;
            }

            current = next.Value;
        }

        return current;
    }

    private static IEnumerable<Box> Children(byte[] data, long start, long end)
    {
        var pos = start;
        while (pos + 8 <= end)
        {
            var size = (long)BinaryPrimitives.ReadUInt32BigEndian(data.AsSpan((int)pos));
            var type = System.Text.Encoding.ASCII.GetString(data, (int)pos + 4, 4);
            var header = 8L;
            if (size == 1)
            {
                if (pos + 16 > end)
                {
                    yield break;
                }

                size = (long)Math.Min(BinaryPrimitives.ReadUInt64BigEndian(data.AsSpan((int)pos + 8)), long.MaxValue);
                header = 16;
            }
            else if (size == 0)
            {
                size = end - pos;
            }

            if (size < header || size > end - pos)
            {
                yield break;
            }

            Guid? uuid = null;
            if (type == "uuid")
            {
                if (header + 16 > size)
                {
                    yield break;
                }

                uuid = new Guid(data.AsSpan((int)(pos + header), 16), bigEndian: true);
                header += 16;
            }

            yield return new Box(type, pos, size, pos + header, uuid);
            pos += size;
        }
    }

    private static bool TryReadHeader(Stream stream, long pos, long limit, out Box box)
    {
        box = default;
        var head = ReadBytes(stream, pos, 32);
        if (head.Length < 8)
        {
            return false;
        }

        var size = (long)BinaryPrimitives.ReadUInt32BigEndian(head);
        var type = System.Text.Encoding.ASCII.GetString(head, 4, 4);
        var header = 8L;
        if (size == 1)
        {
            if (head.Length < 16)
            {
                return false;
            }

            size = (long)Math.Min(BinaryPrimitives.ReadUInt64BigEndian(head.AsSpan(8)), long.MaxValue);
            header = 16;
        }
        else if (size == 0)
        {
            size = limit - pos;
        }

        if (size < header || size > limit - pos)
        {
            return false;
        }

        Guid? uuid = null;
        if (type == "uuid")
        {
            if (head.Length < header + 16)
            {
                return false;
            }

            uuid = new Guid(head.AsSpan((int)header, 16), bigEndian: true);
            header += 16;
        }

        box = new Box(type, pos, size, pos + header, uuid);
        return true;
    }

    private static byte[] ReadBytes(Stream stream, long offset, int length)
    {
        if (offset < 0 || length <= 0 || offset >= stream.Length)
        {
            return [];
        }

        length = (int)Math.Min(length, stream.Length - offset);
        var buffer = new byte[length];
        stream.Position = offset;
        stream.ReadExactly(buffer);
        return buffer;
    }

    private readonly record struct Box(string Type, long Start, long Size, long PayloadStart, Guid? Uuid)
    {
        public long End => Start + Size;
    }
}
