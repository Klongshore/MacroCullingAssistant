using MacroCull.Core.Library;
using MacroCull.Core.Metadata;
using MacroCull.Core.Tests.Helpers;
using SkiaSharp;

namespace MacroCull.Core.Tests.Metadata;

[TestClass]
public class Cr3ReaderTests
{
    private static readonly Lazy<byte[]> FullJpeg = new(() => Synth.ToJpeg(Synth.Texture(720, 480, 5), 90));
    private static readonly Lazy<byte[]> PreviewJpeg = new(() => Synth.ToJpeg(Synth.Texture(160, 120, 6), 70));

    private static Cr3Builder.Layout Sample() => Cr3Builder.Build(FullJpeg.Value, PreviewJpeg.Value);

    [TestMethod]
    public void SyntheticCr3_Read_MetadataFromAllThreeCmtBoxes()
    {
        using var ms = new MemoryStream(Sample().File);

        var m = Cr3Reader.Read(ms)!.Metadata;

        Assert.AreEqual("Canon", m.Make);
        Assert.AreEqual("Canon EOS R7", m.Model);
        Assert.AreEqual(8, m.Orientation);
        Assert.AreEqual(CanonSample.CaptureTime, m.CaptureTime);
        Assert.AreEqual(1.0 / 200, m.ExposureTime!.Value, 1e-9);
        Assert.AreEqual(8.0, m.FNumber!.Value, 1e-9);
        Assert.AreEqual(100, m.Iso);
        Assert.IsTrue(m.FlashFired);
        Assert.AreEqual(CanonSample.Lens, m.Lens);
        Assert.IsTrue(m.ContinuousDrive);
        Assert.IsTrue(m.FocusBracketing);
        Assert.AreEqual(3, m.SequenceNumber);
        Assert.AreEqual(0.25, m.FocusDistanceUpper!.Value, 1e-9);
        Assert.AreEqual(0.24, m.FocusDistanceLower!.Value, 1e-9);
        Assert.AreEqual(30, m.FocusBracketingImageCount);
        Assert.AreEqual(3, m.FocusBracketingIncrement);
    }

    [TestMethod]
    public void TracksWithJpegAndLargerNonJpegSample_Read_FullJpegIsTheJpegTrack()
    {
        var layout = Sample();
        using var ms = new MemoryStream(layout.File);

        var reader = Cr3Reader.Read(ms)!;

        Assert.AreEqual((layout.FullJpegOffset, FullJpeg.Value.Length), reader.FullJpeg);
        var bytes = Cr3Reader.ReadRange(ms, reader.FullJpeg!.Value);
        CollectionAssert.AreEqual(new byte[] { 0xFF, 0xD8, 0xFF }, bytes[..3]);
        using var bmp = SKBitmap.Decode(bytes);
        Assert.AreEqual(720, bmp.Width);
        Assert.AreEqual(480, bmp.Height);
    }

    [TestMethod]
    public void PreviewUuidBox_Read_PrvwJpegFound()
    {
        var layout = Sample();
        using var ms = new MemoryStream(layout.File);

        var reader = Cr3Reader.Read(ms)!;

        Assert.AreEqual((layout.PreviewJpegOffset, PreviewJpeg.Value.Length), reader.PreviewJpeg);
        using var bmp = SKBitmap.Decode(Cr3Reader.ReadRange(ms, reader.PreviewJpeg!.Value));
        Assert.AreEqual(160, bmp.Width);
    }

    [TestMethod]
    public void JpegStream_Read_ReturnsNull()
    {
        using var ms = new MemoryStream(FullJpeg.Value);

        Assert.IsNull(Cr3Reader.Read(ms));
        Assert.IsFalse(Cr3Reader.LooksLikeCr3(ms));
    }

    [TestMethod]
    public void Mp4WithOtherBrand_Read_ReturnsNull()
    {
        using var ms = new MemoryStream(Cr3Builder.Box("ftyp", "isom"u8.ToArray(), new byte[4]));

        Assert.IsNull(Cr3Reader.Read(ms));
    }

    [TestMethod]
    public void TruncatedFile_Read_NeverThrows()
    {
        var file = Sample().File;
        var lengths = Enumerable.Range(0, 2000).Concat(Enumerable.Range(0, 200).Select(i => file.Length * i / 200));
        foreach (var len in lengths.Where(l => l <= file.Length))
        {
            using var ms = new MemoryStream(file, 0, len);
            _ = Cr3Reader.Read(ms);
        }
    }

    [TestMethod]
    public void TruncatedBeforeMdat_Read_MetadataKeptButNoFullJpeg()
    {
        var layout = Sample();
        using var ms = new MemoryStream(layout.File, 0, (int)layout.FullJpegOffset + 100);

        var reader = Cr3Reader.Read(ms)!;

        Assert.IsNull(reader.FullJpeg);
        Assert.AreEqual("Canon EOS R7", reader.Metadata.Model);
    }

    [TestMethod]
    public void RandomlyCorruptedHeaders_Read_NeverThrows()
    {
        var original = Sample().File;
        var headerEnd = (int)Sample().FullJpegOffset;
        var rng = new Random(7);
        for (var round = 0; round < 1500; round++)
        {
            var bytes = (byte[])original.Clone();
            for (var f = rng.Next(1, 6); f > 0; f--)
            {
                bytes[rng.Next(12, headerEnd)] = (byte)rng.Next(256);
            }

            using var ms = new MemoryStream(bytes);
            _ = Cr3Reader.Read(ms);
        }
    }

    [TestMethod]
    public void ChildBoxWithHugeLargeSize_Read_DoesNotThrow()
    {
        // A box inside moov whose 64-bit size makes position + size overflow to a negative number. The box before
        // it ends in a non-zero byte, which the wrapped position then reads as the next box's size.
        var evil = Cr3Builder.Concat(Cr3Builder.U32(1), "free"u8.ToArray(), Cr3Builder.U64(ulong.MaxValue), new byte[16]);
        var file = Cr3Builder.Concat(
            Cr3Builder.Box("ftyp", "crx "u8.ToArray(), new byte[4]),
            Cr3Builder.Box("moov", Cr3Builder.Box("free", [0, 0, 0, 0, 0, 0, 0, 1]), evil));
        using var ms = new MemoryStream(file);

        var reader = Cr3Reader.Read(ms);

        Assert.IsNotNull(reader);
        Assert.IsNull(reader.FullJpeg);
    }

    [TestMethod]
    public void TopLevelBoxWithHugeLargeSize_Read_DoesNotThrow()
    {
        var evil = Cr3Builder.Concat(Cr3Builder.U32(1), "moov"u8.ToArray(), Cr3Builder.U64(ulong.MaxValue), new byte[16]);
        var file = Cr3Builder.Concat(Cr3Builder.Box("ftyp", "crx "u8.ToArray(), new byte[4]), evil);
        using var ms = new MemoryStream(file);

        Assert.IsNotNull(Cr3Reader.Read(ms));
    }

    [TestMethod]
    public void Cr3FileOnDisk_PhotoReaderReadAndAnalyze_ProducesMetadataAnalysisAndThumbnail()
    {
        using var dir = TempDir.Create();
        var path = Path.Combine(dir.Path, "IMG_0001.CR3");
        File.WriteAllBytes(path, Sample().File);
        var shot = new Shot(dir.Path, "IMG_0001") { RawPath = path };
        var reader = new PhotoReader();

        shot.Metadata = reader.ReadMetadata(shot);
        var (analysis, thumb) = reader.Analyze(shot);

        Assert.AreEqual(CanonSample.CaptureTime, shot.Metadata.CaptureTime);
        Assert.AreEqual(480, analysis.Width, "orientation 8 turns the 720x480 preview upright");
        Assert.AreEqual(720, analysis.Height);
        Assert.HasCount(256, analysis.Signature);
        Assert.IsGreaterThan(50.0, analysis.Sharpness.Score);
        using var tb = SKBitmap.Decode(thumb);
        Assert.AreEqual(320, Math.Max(tb.Width, tb.Height));
        Assert.IsGreaterThan(tb.Width, tb.Height);
    }

    [TestMethod]
    public void Cr3WithoutJpegTrackAndNoJpegFile_ReadFullJpeg_FallsBackToPrvw()
    {
        using var dir = TempDir.Create();
        var layout = Sample();
        var file = layout.File;

        // Break the JPEG track by overwriting the full JPEG's start marker.
        file[layout.FullJpegOffset] = 0x00;
        var path = Path.Combine(dir.Path, "IMG_0002.CR3");
        File.WriteAllBytes(path, file);

        var bytes = new PhotoReader().ReadFullJpeg(new Shot(dir.Path, "IMG_0002") { RawPath = path });

        Assert.AreEqual(PreviewJpeg.Value.Length, bytes!.Length);
    }
}
