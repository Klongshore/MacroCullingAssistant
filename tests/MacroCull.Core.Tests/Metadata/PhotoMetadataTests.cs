using System.Globalization;
using MacroCull.Core.Metadata;

namespace MacroCull.Core.Tests.Metadata;

[TestClass]
public class PhotoMetadataTests
{
    [TestMethod]
    public void FullExposureDetails_ExposureSummary_ListsAllParts()
    {
        var m = new PhotoMetadata { FocalLength = 100, FNumber = 8, ExposureTime = 1.0 / 200, Iso = 100, FlashFired = true };

        Assert.AreEqual("100mm f/8 1/200s ISO 100 flash", WithInvariantCulture(() => m.ExposureSummary));
    }

    [TestMethod]
    public void NoFlashAndFractionalAperture_ExposureSummary_OmitsFlash()
    {
        var m = new PhotoMetadata { FocalLength = 65, FNumber = 5.6, ExposureTime = 1.0 / 160, Iso = 200, FlashFired = false };

        Assert.AreEqual("65mm f/5.6 1/160s ISO 200", WithInvariantCulture(() => m.ExposureSummary));
    }

    [TestMethod]
    public void EmptyMetadata_ExposureSummary_IsEmpty()
    {
        Assert.AreEqual(string.Empty, PhotoMetadata.Empty.ExposureSummary);
    }

    [TestMethod]
    [DataRow(1.0 / 200, "1/200s")]
    [DataRow(1.0 / 8000, "1/8000s")]
    [DataRow(1.0 / 4, "1/4s")]
    [DataRow(0.5, "0.5s")]
    [DataRow(2.0, "2s")]
    [DataRow(0.0, "?")]
    [DataRow(-1.0, "?")]
    public void ShutterSeconds_FormatShutter_ReadsLikeACamera(double seconds, string expected)
    {
        Assert.AreEqual(expected, WithInvariantCulture(() => PhotoMetadata.FormatShutter(seconds)));
    }

    [TestMethod]
    public void SlightlyDifferentRoundingOfSameSettings_SameExposureSettings_IsTrue()
    {
        var a = new PhotoMetadata { ExposureTime = 0.005, FNumber = 8, Iso = 100 };
        var b = new PhotoMetadata { ExposureTime = 0.00501, FNumber = 8.05, Iso = 100 };

        Assert.IsTrue(a.SameExposureSettings(b));
    }

    [TestMethod]
    public void DifferentIso_SameExposureSettings_IsFalse()
    {
        var a = new PhotoMetadata { ExposureTime = 0.005, FNumber = 8, Iso = 100 };

        Assert.IsFalse(a.SameExposureSettings(a with { Iso = 200 }));
        Assert.IsFalse(a.SameExposureSettings(a with { FNumber = null }));
    }

    [TestMethod]
    [DataRow("2026:12:14 09:31:05", "45", "2026-12-14T09:31:05.4500000")]
    [DataRow("2026:12:14 09:31:05", "4", "2026-12-14T09:31:05.4000000")]
    [DataRow("2026:12:14 09:31:05", "045", "2026-12-14T09:31:05.0450000")]
    [DataRow("2026:12:14 09:31:05", "  ", "2026-12-14T09:31:05.0000000")]
    [DataRow("2026:12:14 09:31:05 ", null, "2026-12-14T09:31:05.0000000")]
    public void ExifDateAndSubSeconds_ParseDate_CombinesThem(string value, string? subSec, string expected)
    {
        Assert.AreEqual(DateTime.Parse(expected, CultureInfo.InvariantCulture), ExifParser.ParseDate(value, subSec));
    }

    [TestMethod]
    [DataRow("0000:00:00 00:00:00")]
    [DataRow("")]
    [DataRow("2026-12-14 09:31:05")]
    public void UnusableDate_ParseDate_ReturnsNull(string value)
    {
        Assert.IsNull(ExifParser.ParseDate(value, "45"));
    }

    private static T WithInvariantCulture<T>(Func<T> func)
    {
        var old = CultureInfo.CurrentCulture;
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.InvariantCulture;
            return func();
        }
        finally
        {
            CultureInfo.CurrentCulture = old;
        }
    }
}
