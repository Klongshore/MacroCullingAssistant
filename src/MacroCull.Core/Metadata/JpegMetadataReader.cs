namespace MacroCull.Core.Metadata;

/// <summary>Reads Exif (APP1) and the frame size from a JPEG without decoding it.</summary>
public static class JpegMetadataReader
{
    public static PhotoMetadata Read(Stream stream)
    {
        var m = PhotoMetadata.Empty;
        stream.Position = 0;
        if (stream.ReadByte() != 0xFF || stream.ReadByte() != 0xD8)
        {
            return m;
        }

        while (stream.Position < stream.Length)
        {
            var b = stream.ReadByte();
            if (b != 0xFF)
            {
                return m;
            }

            int marker;
            do
            {
                marker = stream.ReadByte();
            }
            while (marker == 0xFF);

            if (marker is < 0 or 0xD9 or 0xDA)
            {
                return m;
            }

            if (marker is 0x01 or (>= 0xD0 and <= 0xD7))
            {
                continue;
            }

            var hi = stream.ReadByte();
            var lo = stream.ReadByte();
            if (hi < 0 || lo < 0)
            {
                return m;
            }

            var len = (hi << 8) | lo;
            if (len < 2)
            {
                return m;
            }

            var segmentStart = stream.Position;
            if (marker == 0xE1 && len > 8)
            {
                var payload = new byte[len - 2];
                if (stream.ReadAtLeast(payload, payload.Length, throwOnEndOfStream: false) == payload.Length
                    && payload.AsSpan(0, 6).SequenceEqual("Exif\0\0"u8)
                    && TiffReader.Open(payload, 6) is { } tiff)
                {
                    m = ExifParser.ApplyIfd0(m, tiff);
                }
            }
            else if (marker is 0xC0 or 0xC1 or 0xC2 && len >= 7)
            {
                var sof = new byte[5];
                if (stream.ReadAtLeast(sof, 5, throwOnEndOfStream: false) == 5 && m.Width is null)
                {
                    m = m with { Height = (sof[1] << 8) | sof[2], Width = (sof[3] << 8) | sof[4] };
                }
            }

            stream.Position = segmentStart + len - 2;
        }

        return m;
    }
}
