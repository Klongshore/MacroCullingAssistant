using System.Buffers.Binary;
using System.Text;

namespace MacroCull.Core.Tests.Helpers;

/// <summary>One IFD entry as written: either a value (inline or in the data area) or a raw offset.</summary>
internal sealed record TiffEntry(ushort Tag, ushort Type, uint Count, byte[]? Data, int? Offset = null);

/// <summary>
/// Writes TIFF-structured blocks (Exif, CR3 CMT boxes, Canon maker notes) by hand, in either byte order.
/// Offsets are relative to the start of the block (the TIFF header).
/// </summary>
internal sealed class TiffWriter
{
    private readonly List<byte> _buf = [];

    public TiffWriter(bool littleEndian)
    {
        LittleEndian = littleEndian;
        _buf.AddRange(littleEndian ? "II"u8.ToArray() : "MM"u8.ToArray());
        _buf.AddRange(U16(42));
        _buf.AddRange(U32(0));
    }

    public bool LittleEndian { get; }

    public int Position => _buf.Count;

    public void SetFirstIfd(int offset) => Put(4, U32((uint)offset));

    /// <summary>Appends an IFD and its data area; returns the IFD's offset.</summary>
    public int WriteIfd(IEnumerable<TiffEntry> entries)
    {
        if (_buf.Count % 2 == 1)
        {
            _buf.Add(0);
        }

        var list = entries.OrderBy(e => e.Tag).ToList();
        var ifd = _buf.Count;
        _buf.AddRange(U16((ushort)list.Count));
        var entryStart = _buf.Count;
        _buf.AddRange(new byte[(12 * list.Count) + 4]);
        for (var i = 0; i < list.Count; i++)
        {
            var e = list[i];
            var at = entryStart + (i * 12);
            Put(at, U16(e.Tag));
            Put(at + 2, U16(e.Type));
            Put(at + 4, U32(e.Count));
            if (e.Offset is { } o)
            {
                Put(at + 8, U32((uint)o));
            }
            else if (e.Data!.Length <= 4)
            {
                Put(at + 8, e.Data);
            }
            else
            {
                if (_buf.Count % 2 == 1)
                {
                    _buf.Add(0);
                }

                Put(at + 8, U32((uint)_buf.Count));
                _buf.AddRange(e.Data);
            }
        }

        return ifd;
    }

    public byte[] ToArray() => [.. _buf];

    public TiffEntry Ascii(ushort tag, string value)
    {
        var bytes = Encoding.ASCII.GetBytes(value + "\0");
        return new TiffEntry(tag, 2, (uint)bytes.Length, bytes);
    }

    public TiffEntry Short(ushort tag, ushort value) => new(tag, 3, 1, U16(value));

    public TiffEntry Long(ushort tag, uint value) => new(tag, 4, 1, U32(value));

    public TiffEntry Rational(ushort tag, uint numerator, uint denominator) =>
        new(tag, 5, 1, [.. U32(numerator), .. U32(denominator)]);

    public TiffEntry Int16Array(ushort tag, short[] values) =>
        new(tag, 3, (uint)values.Length, values.SelectMany(v => U16((ushort)v)).ToArray());

    public TiffEntry Int32Array(ushort tag, int[] values) =>
        new(tag, 4, (uint)values.Length, values.SelectMany(v => U32((uint)v)).ToArray());

    public static TiffEntry Pointer(ushort tag, ushort type, uint count, int offset) => new(tag, type, count, null, offset);

    private void Put(int at, byte[] bytes)
    {
        for (var i = 0; i < bytes.Length; i++)
        {
            _buf[at + i] = bytes[i];
        }
    }

    private byte[] U16(ushort v)
    {
        var b = new byte[2];
        if (LittleEndian)
        {
            BinaryPrimitives.WriteUInt16LittleEndian(b, v);
        }
        else
        {
            BinaryPrimitives.WriteUInt16BigEndian(b, v);
        }

        return b;
    }

    private byte[] U32(uint v)
    {
        var b = new byte[4];
        if (LittleEndian)
        {
            BinaryPrimitives.WriteUInt32LittleEndian(b, v);
        }
        else
        {
            BinaryPrimitives.WriteUInt32BigEndian(b, v);
        }

        return b;
    }
}
