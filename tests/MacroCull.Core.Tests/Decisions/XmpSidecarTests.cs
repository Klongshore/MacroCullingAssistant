using System.Xml;
using System.Xml.Linq;
using MacroCull.Core.Decisions;
using MacroCull.Core.Tests.Helpers;

namespace MacroCull.Core.Tests.Decisions;

[TestClass]
public class XmpSidecarTests
{
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Xmp = "http://ns.adobe.com/xap/1.0/";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace Darktable = "http://darktable.sf.net/";

    private const string DarktableXmp = """
        <?xml version="1.0" encoding="UTF-8"?>
        <x:xmpmeta xmlns:x="adobe:ns:meta/" x:xmptk="XMP Core 4.4.0-Exiv2">
         <rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
          <rdf:Description rdf:about=""
            xmlns:xmp="http://ns.adobe.com/xap/1.0/"
            xmlns:dc="http://purl.org/dc/elements/1.1/"
            xmlns:darktable="http://darktable.sf.net/"
            xmp:Label="Red"
            darktable:xmp_version="5"
            darktable:history_end="2">
           <xmp:Rating>1</xmp:Rating>
           <dc:subject>
            <rdf:Bag>
             <rdf:li>beetle</rdf:li>
            </rdf:Bag>
           </dc:subject>
           <darktable:history>
            <rdf:Seq>
             <rdf:li darktable:operation="exposure" darktable:enabled="1" darktable:params="0000000000"/>
             <rdf:li darktable:operation="filmicrgb" darktable:enabled="1" darktable:params="1111111111"/>
            </rdf:Seq>
           </darktable:history>
          </rdf:Description>
         </rdf:RDF>
        </x:xmpmeta>
        """;

    private static readonly SidecarOptions Options = new();

    private static XDocument Load(string path) => XDocument.Load(path);

    private static string? Prop(XDocument doc, XName name) =>
        doc.Descendants(Rdf + "Description").Select(d => d.Attribute(name)?.Value ?? d.Element(name)?.Value).FirstOrDefault(v => v is not null);

    private static List<string> Keywords(XDocument doc) =>
        doc.Descendants(Dc + "subject").Descendants(Rdf + "li").Select(li => li.Value).ToList();

    [TestMethod]
    public void NoSidecar_KeepWithThreeStars_NewSidecarWithRatingAndGreenLabel()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");

        var written = XmpSidecar.Write(photo, Decision.Keep(3), Options);

        CollectionAssert.AreEqual(new[] { Path.Combine(dir.Path, "IMG_1.xmp") }, written.ToArray());
        var doc = Load(written[0]);
        Assert.AreEqual("3", Prop(doc, Xmp + "Rating"));
        Assert.AreEqual("Green", Prop(doc, Xmp + "Label"));
        Assert.AreEqual(Decision.Keep(3), XmpSidecar.Read(photo, Options));
    }

    [TestMethod]
    public void KeptPhoto_Rejected_RatingMinusOneAndLabelRemoved()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");
        XmpSidecar.Write(photo, Decision.Keep(4), Options);

        XmpSidecar.Write(photo, Decision.Reject(), Options);

        var doc = Load(XmpSidecar.AdobePath(photo));
        Assert.AreEqual("-1", Prop(doc, Xmp + "Rating"));
        Assert.IsNull(Prop(doc, Xmp + "Label"));
        Assert.AreEqual(Decision.Reject(), XmpSidecar.Read(photo, Options));
    }

    [TestMethod]
    public void NoKeepLabelConfigured_KeepWithTwoStarsWritten_ReadsBackAsKeep()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");
        var options = Options with { KeepLabel = string.Empty };

        XmpSidecar.Write(photo, Decision.Keep(2), options);

        Assert.IsNull(Prop(Load(XmpSidecar.AdobePath(photo)), Xmp + "Label"));
        Assert.AreEqual(Decision.Keep(2), XmpSidecar.Read(photo, options));
    }

    [TestMethod]
    public void GreenLabelConfigured_StarsWithoutLabel_ReadAsUndecidedWithStars()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");
        XmpSidecar.Write(photo, Decision.Keep(2), Options with { KeepLabel = string.Empty });

        Assert.AreEqual(new Decision(Pick.None, 2), XmpSidecar.Read(photo, Options));
    }

    [TestMethod]
    public void NoSidecar_NoDecisionWritten_NothingCreated()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");

        XmpSidecar.Write(photo, Decision.None, Options with { WriteDarktableSidecar = true });

        CollectionAssert.AreEqual(new[] { "IMG_1.CR3" }, dir.AllFiles());
        Assert.AreEqual(Decision.None, XmpSidecar.Read(photo, Options));
    }

    [TestMethod]
    public void KeptPhoto_DecisionClearedToNone_RatingAndLabelGone()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");
        XmpSidecar.Write(photo, Decision.Keep(2), Options);

        XmpSidecar.Write(photo, Decision.None, Options);

        var doc = Load(XmpSidecar.AdobePath(photo));
        Assert.IsNull(Prop(doc, Xmp + "Rating"));
        Assert.IsNull(Prop(doc, Xmp + "Label"));
        Assert.AreEqual(Decision.None, XmpSidecar.Read(photo, Options));
    }

    [TestMethod]
    public void KeepWithoutStarsAndDefaultStarsSet_Written_DefaultStarsUsed()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");

        XmpSidecar.Write(photo, Decision.Keep(), Options with { DefaultKeepStars = 2 });

        Assert.AreEqual("2", Prop(Load(XmpSidecar.AdobePath(photo)), Xmp + "Rating"));
    }

    [TestMethod]
    public void ExistingDarktableSidecar_KeepDecision_PreservesHistoryAndSetsRating()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");
        var dt = dir.File("IMG_1.CR3.xmp", System.Text.Encoding.UTF8.GetBytes(DarktableXmp));

        var written = XmpSidecar.Write(photo, Decision.Keep(4), Options);

        CollectionAssert.Contains(written.ToList(), dt);
        var doc = Load(dt);
        var history = doc.Descendants(Darktable + "history").Descendants(Rdf + "li").ToList();
        Assert.HasCount(2, history);
        Assert.AreEqual("filmicrgb", history[1].Attribute(Darktable + "operation")!.Value);
        Assert.AreEqual("2", doc.Descendants(Rdf + "Description").Single().Attribute(Darktable + "history_end")!.Value);
        var ratingElement = doc.Descendants(Xmp + "Rating").Single();
        Assert.AreEqual("4", ratingElement.Value, "the rating stays an element where darktable put it");
        Assert.IsNull(doc.Descendants(Rdf + "Description").Single().Attribute(Xmp + "Rating"));
    }

    [TestMethod]
    public void ExistingSidecarWithForeignRedLabel_KeepDecision_RedLabelSurvives()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");
        var dt = dir.File("IMG_1.CR3.xmp", System.Text.Encoding.UTF8.GetBytes(DarktableXmp));

        XmpSidecar.Write(photo, Decision.Keep(4), Options);
        XmpSidecar.Write(photo, Decision.Reject(), Options);

        Assert.AreEqual("Red", Prop(Load(dt), Xmp + "Label"));
    }

    [TestMethod]
    public void StackFrame_KeptThenRejected_StackKeywordsAddedThenRemovedOthersStay()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");
        var dt = dir.File("IMG_1.CR3.xmp", System.Text.Encoding.UTF8.GetBytes(DarktableXmp));
        var stack = new SidecarExtras(71.4, "StackFrame", "focus stack 2026-12-14 09:31:05");

        XmpSidecar.Write(photo, Decision.Keep(), Options, stack);
        var kept = Keywords(Load(dt));
        XmpSidecar.Write(photo, Decision.Reject(), Options, stack with { StackKeyword = null });
        var rejected = Keywords(Load(dt));

        CollectionAssert.AreEquivalent(new[] { "beetle", "focus stack", "focus stack 2026-12-14 09:31:05" }, kept);
        CollectionAssert.AreEqual(new[] { "beetle" }, rejected);
    }

    [TestMethod]
    public void NewSidecarForStackFrame_KeptThenRejected_SubjectRemovedWhenEmpty()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");
        var stack = new SidecarExtras(71.4, "StackFrame", "focus stack 2026-12-14 09:31:05");

        XmpSidecar.Write(photo, Decision.Keep(), Options, stack);
        var kept = Load(XmpSidecar.AdobePath(photo));
        XmpSidecar.Write(photo, Decision.Reject(), Options, stack with { StackKeyword = null });
        var rejected = Load(XmpSidecar.AdobePath(photo));

        CollectionAssert.AreEqual(new[] { "focus stack", "focus stack 2026-12-14 09:31:05" }, Keywords(kept));
        Assert.AreEqual("71", Prop(kept, XNamespace.Get(XmpSidecar.AppNamespace) + "Sharpness"));
        Assert.AreEqual("StackFrame", Prop(kept, XNamespace.Get(XmpSidecar.AppNamespace) + "Verdict"));
        Assert.IsFalse(rejected.Descendants(Dc + "subject").Any());
    }

    [TestMethod]
    public void StackFrame_KeptTwice_KeywordsNotRepeated()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");
        var stack = new SidecarExtras(70, "StackFrame", "focus stack 2026-12-14 09:31:05");

        XmpSidecar.Write(photo, Decision.Keep(), Options, stack);
        XmpSidecar.Write(photo, Decision.Keep(3), Options, stack);

        Assert.HasCount(2, Keywords(Load(XmpSidecar.AdobePath(photo))));
    }

    [TestMethod]
    public void ExistingSidecar_WrittenTwiceWithBackupFolder_OriginalBackedUpOnce()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");
        var dt = dir.File("IMG_1.CR3.xmp", System.Text.Encoding.UTF8.GetBytes(DarktableXmp));
        var backups = Path.Combine(dir.Path, "backups");
        var options = Options with { BackupFolder = backups };

        XmpSidecar.Write(photo, Decision.Keep(2), options);
        XmpSidecar.Write(photo, Decision.Reject(), options);
        XmpSidecar.Write(photo, Decision.Keep(5), options);

        var copies = Directory.GetFiles(backups, "*-IMG_1.CR3.xmp");
        Assert.HasCount(1, copies);
        Assert.AreEqual(DarktableXmp, File.ReadAllText(copies[0]));
        Assert.AreEqual(Path.GetFullPath(dt), File.ReadAllText(copies[0] + ".source.txt"));
    }

    [TestMethod]
    public void WriteDarktableSidecarOption_Keep_WritesBothFiles()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");

        var written = XmpSidecar.Write(photo, Decision.Keep(1), Options with { WriteDarktableSidecar = true });

        CollectionAssert.AreEquivalent(new[] { "IMG_1.CR3", "IMG_1.CR3.xmp", "IMG_1.xmp" }, dir.AllFiles());
        Assert.HasCount(2, written);
        Assert.AreEqual("1", Prop(Load(XmpSidecar.DarktablePath(photo)), Xmp + "Rating"));
    }

    [TestMethod]
    public void SidecarWithDoctype_Read_TreatedAsNoDecision()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");
        var secret = dir.File("secret.txt", "5"u8.ToArray());
        var evil = $"""
            <?xml version="1.0"?>
            <!DOCTYPE x [ <!ENTITY e SYSTEM "file://{secret}"> ]>
            <x:xmpmeta xmlns:x="adobe:ns:meta/"><rdf:RDF xmlns:rdf="http://www.w3.org/1999/02/22-rdf-syntax-ns#">
            <rdf:Description xmlns:xmp="http://ns.adobe.com/xap/1.0/"><xmp:Rating>&e;</xmp:Rating></rdf:Description>
            </rdf:RDF></x:xmpmeta>
            """;
        dir.File("IMG_1.xmp", System.Text.Encoding.UTF8.GetBytes(evil));

        Assert.AreEqual(Decision.None, XmpSidecar.Read(photo, Options));
    }

    [TestMethod]
    public void SidecarWithDoctype_Write_RefusedAndFileUntouched()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");
        var content = """<?xml version="1.0"?><!DOCTYPE x [ <!ENTITY e "boom"> ]><x:xmpmeta xmlns:x="adobe:ns:meta/"/>""";
        var path = dir.File("IMG_1.xmp", System.Text.Encoding.UTF8.GetBytes(content));

        Assert.ThrowsExactly<XmlException>(() => XmpSidecar.Write(photo, Decision.Keep(1), Options));
        Assert.AreEqual(content, File.ReadAllText(path));
    }

    [TestMethod]
    public void AdobeAndDarktableSidecars_Read_AdobeWins()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");
        dir.File("IMG_1.CR3.xmp", System.Text.Encoding.UTF8.GetBytes(DarktableXmp));
        XmpSidecar.Write(photo, Decision.Reject(), Options with { WriteDarktableSidecar = false });
        File.WriteAllText(XmpSidecar.DarktablePath(photo), DarktableXmp);

        Assert.AreEqual(Decision.Reject(), XmpSidecar.Read(photo, Options));
    }

    [TestMethod]
    public void SidecarWithStarsButForeignLabel_Read_UndecidedWithStars()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");
        dir.File("IMG_1.CR3.xmp", System.Text.Encoding.UTF8.GetBytes(DarktableXmp));

        Assert.AreEqual(new Decision(Pick.None, 1), XmpSidecar.Read(photo, Options));
    }

    [TestMethod]
    public void NotXml_Read_NoDecision()
    {
        using var dir = TempDir.Create();
        var photo = dir.File("IMG_1.CR3");
        dir.File("IMG_1.xmp", "this is not xml"u8.ToArray());

        Assert.AreEqual(Decision.None, XmpSidecar.Read(photo, Options));
    }
}
