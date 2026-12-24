using System.Buffers.Binary;
using System.Text;

namespace MacroCull.Core.Metadata;

/// <summary>One entry of a TIFF/Exif image file directory.</summary>
internal readonly record struct IfdEntry(ushort Tag, ushort Type, uint Count, int DataOffset);

/// <summary>
/// Minimal, bounds-checked reader for TIFF-structured blocks (Exif, Canon CR3 CMT boxes, Canon maker notes).
/// All offsets inside the block are relative to <see cref="TiffStart"/>.
/// </summary>
internal sealed class TiffReader
{
    private readonly byte[] _data;

    private TiffReader(byte[] data, int tiffStart, bool littleEndian)
    {
        _data = data;
        TiffStart = tiffStart;
        LittleEndian = littleEndian;
    }

    public int TiffStart { get; }

    public bool LittleEndian { get; }

    public int Length => _data.Length;

    /// <summary>Reads the "II*\0" / "MM\0*" header at <paramref name="tiffStart"/>.</summary>
    public static TiffReader? Open(byte[] data, int tiffStart = 0)
    {
        if (tiffStart < 0 || tiffStart + 8 > data.Length)
        {
            return null;
        }

        bool little;
        if (data[tiffStart] == (byte)'I' && data[tiffStart + 1] == (byte)'I')
        {
            little = true;
        }
        else if (data[tiffStart] == (byte)'M' && data[tiffStart + 1] == (byte)'M')
        {
            little = false;
        }
        else
        {
            return null;
        }

        var reader = new TiffReader(data, tiffStart, little);
        return reader.U16(tiffStart + 2) == 42 ? reader : null;
    }

    /// <summary>Absolute offset of the first IFD, or -1.</summary>
    public int FirstIfdOffset
    {
        get
        {
            var rel = U32(TiffStart + 4);
            return ToAbsolute(rel);
        }
    }

    public int ToAbsolute(uint relative)
    {
        var abs = (long)TiffStart + relative;
        return abs >= 0 && abs < _data.Length ? (int)abs : -1;
    }

    public ushort U16(int offset) => InRange(offset, 2)
        ? (LittleEndian ? BinaryPrimitives.ReadUInt16LittleEndian(_data.AsSpan(offset)) : BinaryPrimitives.ReadUInt16BigEndian(_data.AsSpan(offset)))
        : (ushort)0;

    public uint U32(int offset) => InRange(offset, 4)
        ? (LittleEndian ? BinaryPrimitives.ReadUInt32LittleEndian(_data.AsSpan(offset)) : BinaryPrimitives.ReadUInt32BigEndian(_data.AsSpan(offset)))
        : 0u;

    public bool InRange(int offset, int length) => offset >= 0 && length >= 0 && (long)offset + length <= _data.Length;

    /// <summary>Reads the IFD at an absolute offset. Returns an empty dictionary when it is out of range.</summary>
    public Dictionary<ushort, IfdEntry> ReadIfd(int absoluteOffset)
    {
        var entries = new Dictionary<ushort, IfdEntry>();
        if (!InRange(absoluteOffset, 2))
        {
            return entries;
        }

        int count = U16(absoluteOffset);
        if (count > 1000)
        {
            return entries;
        }

        for (var i = 0; i < count; i++)
        {
            var e = absoluteOffset + 2 + (i * 12);
            if (!InRange(e, 12))
            {
                break;
            }

            var tag = U16(e);
            var type = U16(e + 2);
            var n = U32(e + 4);
            var size = TypeSize(type) * (long)n;
            int dataOffset;
            if (size <= 4)
            {
                dataOffset = e + 8;
            }
            else
            {
                dataOffset = ToAbsolute(U32(e + 8));
                if (dataOffset < 0 || size > int.MaxValue || !InRange(dataOffset, (int)size))
                {
                    continue;
                }
            }

            entries.TryAdd(tag, new IfdEntry(tag, type, n, dataOffset));
        }

        return entries;
    }

    public static int TypeSize(ushort type) => type switch
    {
        1 or 2 or 6 or 7 => 1,
        3 or 8 => 2,
        4 or 9 or 11 or 13 => 4,
        5 or 10 or 12 => 8,
        _ => 0,
    };

    public string? GetString(IfdEntry e)
    {
        if (e.Type is not (2 or 7) || e.Count == 0 || e.Count > 4096)
        {
            return null;
        }

        var span = _data.AsSpan(e.DataOffset, (int)e.Count);
        var nul = span.IndexOf((byte)0);
        if (nul >= 0)
        {
            span = span[..nul];
        }

        var s = Encoding.UTF8.GetString(span).Trim();
        return s.Length == 0 ? null : s;
    }

    /// <summary>First value of an integer entry (BYTE, SHORT, LONG and signed variants).</summary>
    public long? GetInteger(IfdEntry e, int index = 0)
    {
        if (index < 0 || index >= e.Count)
        {
            return null;
        }

        return e.Type switch
        {
            1 or 7 => _data[e.DataOffset + index],
            6 => (sbyte)_data[e.DataOffset + index],
            3 => U16(e.DataOffset + (index * 2)),
            8 => (short)U16(e.DataOffset + (index * 2)),
            4 or 13 => U32(e.DataOffset + (index * 4)),
            9 => (int)U32(e.DataOffset + (index * 4)),
            _ => null,
        };
    }

    public double? GetRational(IfdEntry e, int index = 0)
    {
        if (index < 0 || index >= e.Count)
        {
            return null;
        }

        if (e.Type is 5 or 10)
        {
            var o = e.DataOffset + (index * 8);
            double num = e.Type == 5 ? U32(o) : (int)U32(o);
            double den = e.Type == 5 ? U32(o + 4) : (int)U32(o + 4);
            return den == 0 ? null : num / den;
        }

        return GetInteger(e, index);
    }

    /// <summary>Signed 16-bit array (Canon binary maker note records).</summary>
    public short[] GetInt16Array(IfdEntry e)
    {
        var size = TypeSize(e.Type) * (long)e.Count;
        var n = (int)Math.Min(size / 2, 4096);
        var result = new short[n];
        for (var i = 0; i < n; i++)
        {
            result[i] = (short)U16(e.DataOffset + (i * 2));
        }

        return result;
    }

    /// <summary>Signed 32-bit array (Canon binary maker note records).</summary>
    public int[] GetInt32Array(IfdEntry e)
    {
        var size = TypeSize(e.Type) * (long)e.Count;
        var n = (int)Math.Min(size / 4, 1024);
        var result = new int[n];
        for (var i = 0; i < n; i++)
        {
            result[i] = (int)U32(e.DataOffset + (i * 4));
        }

        return result;
    }
}
