using MacroCull.Core.Metadata;
using MacroCull.Core.Tests.Helpers;

namespace MacroCull.Core.Tests.Metadata;

[TestClass]
public class JpegMetadataReaderTests
{
    private static readonly Lazy<byte[]> SmallJpeg = new(() => Synth.ToJpeg(Synth.Texture(240, 160, 3), 80));

    private static PhotoMetadata ReadSample(bool littleEndian, ushort flash = 0x10)
    {
        var jpeg = CanonSample.SpliceExif(SmallJpeg.Value, CanonSample.ExifTiff(littleEndian, flash));
        using var ms = new MemoryStream(jpeg);
        return JpegMetadataReader.Read(ms);
    }

    [TestMethod]
    public void CanonExifLittleEndian_Read_CameraAndExposureFieldsParsed()
    {
        var m = ReadSample(littleEndian: true);

        Assert.AreEqual("Canon", m.Make);
        Assert.AreEqual("Canon EOS R7", m.Model);
        Assert.AreEqual(CanonSample.Lens, m.Lens);
        Assert.AreEqual(6, m.Orientation);
        Assert.AreEqual(1.0 / 200, m.ExposureTime!.Value, 1e-9);
        Assert.AreEqual(8.0, m.FNumber!.Value, 1e-9);
        Assert.AreEqual(100, m.Iso);
        Assert.AreEqual(100.0, m.FocalLength!.Value, 1e-9);
        Assert.IsFalse(m.FlashFired);
    }

    [TestMethod]
    public void CanonExifWithSubSeconds_Read_CaptureTimeIncludesFraction()
    {
        var m = ReadSample(littleEndian: true);

        Assert.AreEqual(CanonSample.CaptureTime, m.CaptureTime);
        Assert.AreEqual(450, m.CaptureTime!.Value.Millisecond);
    }

    [TestMethod]
    public void CanonMakerNote_Read_DriveFocusAndBracketingParsed()
    {
        var m = ReadSample(littleEndian: true);

        Assert.IsTrue(m.ContinuousDrive);
        Assert.IsTrue(m.FocusBracketing);
        Assert.AreEqual(3, m.SequenceNumber);
        Assert.AreEqual(0.25, m.FocusDistanceUpper!.Value, 1e-9);
        Assert.AreEqual(0.24, m.FocusDistanceLower!.Value, 1e-9);
        Assert.AreEqual(30, m.FocusBracketingImageCount);
        Assert.AreEqual(3, m.FocusBracketingIncrement);
    }

    [TestMethod]
    public void JpegBody_Read_SizeTakenFromFrameHeader()
    {
        var m = ReadSample(littleEndian: true);

        Assert.AreEqual(240, m.Width);
        Assert.AreEqual(160, m.Height);
    }

    [TestMethod]
    [DataRow((ushort)0x10, false)]
    [DataRow((ushort)0x01, true)]
    [DataRow((ushort)0x19, true)]
    public void FlashTag_Read_FiredBitDecides(ushort flash, bool fired)
    {
        Assert.AreEqual(fired, ReadSample(littleEndian: true, flash).FlashFired);
    }

    [TestMethod]
    public void CanonExifBigEndian_Read_SameValuesAsLittleEndian()
    {
        var m = ReadSample(littleEndian: false);

        Assert.AreEqual("Canon", m.Make);
        Assert.AreEqual("Canon EOS R7", m.Model);
        Assert.AreEqual(6, m.Orientation);
        Assert.AreEqual(1.0 / 200, m.ExposureTime!.Value, 1e-9);
        Assert.AreEqual(8.0, m.FNumber!.Value, 1e-9);
        Assert.AreEqual(100, m.Iso);
        Assert.AreEqual(CanonSample.CaptureTime, m.CaptureTime);
        Assert.AreEqual(3, m.SequenceNumber);
        Assert.AreEqual(0.25, m.FocusDistanceUpper!.Value, 1e-9);
        Assert.AreEqual(30, m.FocusBracketingImageCount);
    }

    [TestMethod]
    public void NotAJpeg_Read_ReturnsEmpty()
    {
        using var ms = new MemoryStream("hello, this is not a picture"u8.ToArray());

        Assert.AreEqual(PhotoMetadata.Empty, JpegMetadataReader.Read(ms));
    }

    [TestMethod]
    public void TruncatedAtEveryLength_Read_NeverThrows()
    {
        var jpeg = CanonSample.SpliceExif(SmallJpeg.Value, CanonSample.ExifTiff(littleEndian: true));
        var limit = Math.Min(jpeg.Length, 1200);
        for (var len = 0; len < limit; len++)
        {
            using var ms = new MemoryStream(jpeg, 0, len);
            _ = JpegMetadataReader.Read(ms);
        }
    }

    [TestMethod]
    [DataRow(true)]
    [DataRow(false)]
    public void RandomlyCorruptedExif_Read_NeverThrows(bool littleEndian)
    {
        var original = CanonSample.SpliceExif(SmallJpeg.Value, CanonSample.ExifTiff(littleEndian));
        var exifEnd = 4 + 6 + CanonSample.ExifTiff(littleEndian).Length + 2;
        var rng = new Random(42);
        for (var round = 0; round < 2000; round++)
        {
            var bytes = (byte[])original.Clone();
            var flips = rng.Next(1, 8);
            for (var f = 0; f < flips; f++)
            {
                // Corrupt the Exif block (past the APP1 length so the segment stays the same size).
                bytes[rng.Next(12, exifEnd)] = (byte)rng.Next(256);
            }

            using var ms = new MemoryStream(bytes);
            _ = JpegMetadataReader.Read(ms);
        }
    }

    [TestMethod]
    public void NonCanonMake_Read_MakerNoteIgnored()
    {
        var tiff = CanonSample.ExifTiff(littleEndian: true);
        var index = tiff.AsSpan().IndexOf("Canon\0"u8);
        "Nikon"u8.CopyTo(tiff.AsSpan(index));
        using var ms = new MemoryStream(CanonSample.SpliceExif(SmallJpeg.Value, tiff));

        var m = JpegMetadataReader.Read(ms);

        Assert.AreEqual("Nikon", m.Make);
        Assert.IsNull(m.SequenceNumber);
        Assert.IsNull(m.FocusBracketing);
        Assert.AreEqual(100, m.Iso);
    }
}
