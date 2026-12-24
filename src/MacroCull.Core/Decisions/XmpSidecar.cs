using System.Globalization;
using System.Text;
using System.Xml;
using System.Xml.Linq;

namespace MacroCull.Core.Decisions;

/// <summary>
/// Reads and writes ratings, labels and keywords in XMP sidecar files next to the photos.
/// Existing sidecars (for example darktable's edit history or Lightroom's settings) are edited in place:
/// only the rating, the label this app sets, this app's keywords and this app's own fields are touched.
/// The photos themselves are never opened for writing.
/// </summary>
public static class XmpSidecar
{
    public const string AppNamespace = "urn:macroculling:1.0";

    private const string StackKeywordPrefix = "focus stack";

    private static readonly XNamespace X = "adobe:ns:meta/";
    private static readonly XNamespace Rdf = "http://www.w3.org/1999/02/22-rdf-syntax-ns#";
    private static readonly XNamespace Xmp = "http://ns.adobe.com/xap/1.0/";
    private static readonly XNamespace Dc = "http://purl.org/dc/elements/1.1/";
    private static readonly XNamespace App = AppNamespace;

    /// <summary>Adobe-style sidecar: IMG_1234.xmp (Lightroom, Bridge, Camera Raw, Capture One).</summary>
    public static string AdobePath(string photoPath) => Path.ChangeExtension(photoPath, ".xmp");

    /// <summary>darktable/digiKam-style sidecar: IMG_1234.CR3.xmp.</summary>
    public static string DarktablePath(string photoPath) => photoPath + ".xmp";

    /// <summary>All sidecars that exist (or would be written) for a photo.</summary>
    public static IEnumerable<string> ExistingSidecars(string photoPath)
    {
        foreach (var p in new[] { AdobePath(photoPath), DarktablePath(photoPath) })
        {
            if (File.Exists(p))
            {
                yield return p;
            }
        }
    }

    /// <summary>Reads a previous decision from the sidecar(s), Adobe-style first.</summary>
    public static Decision Read(string photoPath, SidecarOptions options)
    {
        foreach (var path in new[] { AdobePath(photoPath), DarktablePath(photoPath) })
        {
            if (!File.Exists(path))
            {
                continue;
            }

            try
            {
                var doc = Load(path);
                var rating = GetProperty(doc, Xmp + "Rating");
                var label = GetProperty(doc, Xmp + "Label");
                var stars = int.TryParse(rating, NumberStyles.Integer, CultureInfo.InvariantCulture, out var r) ? r : 0;
                if (stars < 0)
                {
                    return Decision.Reject();
                }

                // With no keep label configured, stars are the only sign of a keep.
                var kept = string.IsNullOrEmpty(options.KeepLabel)
                    ? stars > 0
                    : string.Equals(label, options.KeepLabel, StringComparison.OrdinalIgnoreCase);
                return kept ? Decision.Keep(stars) : new Decision(Pick.None, Math.Clamp(stars, 0, 5));
            }
            catch (Exception ex) when (ex is XmlException or IOException or UnauthorizedAccessException)
            {
                // An unreadable sidecar is treated as "no decision"; it is not overwritten unless the user decides.
            }
        }

        return Decision.None;
    }

    /// <summary>Writes the decision for one photo. Returns the sidecar paths written.</summary>
    public static IReadOnlyList<string> Write(string photoPath, Decision decision, SidecarOptions options, SidecarExtras? extras = null)
    {
        var targets = new List<string> { AdobePath(photoPath) };
        var darktable = DarktablePath(photoPath);
        if (options.WriteDarktableSidecar || File.Exists(darktable))
        {
            targets.Add(darktable);
        }

        foreach (var target in targets)
        {
            WriteOne(target, decision, options, extras);
        }

        return targets;
    }

    private static void WriteOne(string path, Decision decision, SidecarOptions options, SidecarExtras? extras)
    {
        if (!File.Exists(path) && decision == Decision.None)
        {
            // Nothing to record and nothing to clear.
            return;
        }

        XDocument doc;
        if (File.Exists(path))
        {
            BackUp(path, options.BackupFolder);
            doc = Load(path);
        }
        else
        {
            doc = NewDocument();
        }

        var description = MainDescription(doc);

        // Rating: stars for kept or undecided frames, -1 for rejects (the XMP convention for "rejected").
        var stars = decision.Pick == Pick.Keep && decision.Stars == 0 ? options.DefaultKeepStars : decision.Stars;
        string? rating = decision.Pick switch
        {
            Pick.Reject => "-1",
            _ when stars > 0 => stars.ToString(CultureInfo.InvariantCulture),
            _ => null,
        };
        SetProperty(doc, description, Xmp + "Rating", rating, _ => true);

        // Label: only add or remove the label this app uses, so a label someone set elsewhere survives.
        if (!string.IsNullOrEmpty(options.KeepLabel))
        {
            var label = decision.Pick == Pick.Keep ? options.KeepLabel : null;
            SetProperty(doc, description, Xmp + "Label", label, existing =>
                existing is null || string.Equals(existing, options.KeepLabel, StringComparison.OrdinalIgnoreCase));
        }

        if (extras is not null)
        {
            SetProperty(doc, description, App + "Sharpness", extras.Sharpness?.ToString("0", CultureInfo.InvariantCulture), _ => true);
            SetProperty(doc, description, App + "Verdict", extras.Verdict, _ => true);
            if (options.TagFocusStacks)
            {
                SetStackKeywords(description, extras.StackKeyword);
            }
        }

        SaveAtomic(doc, path);
    }

    private static XDocument NewDocument() => new(
        new XElement(X + "xmpmeta",
            new XAttribute(XNamespace.Xmlns + "x", X),
            new XAttribute(X + "xmptk", "Macro Culling Assistant 1.0"),
            new XElement(Rdf + "RDF",
                new XAttribute(XNamespace.Xmlns + "rdf", Rdf),
                new XElement(Rdf + "Description",
                    new XAttribute(Rdf + "about", string.Empty),
                    new XAttribute(XNamespace.Xmlns + "xmp", Xmp),
                    new XAttribute(XNamespace.Xmlns + "dc", Dc),
                    new XAttribute(XNamespace.Xmlns + "mcull", App)))));

    private static XDocument Load(string path)
    {
        var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null, IgnoreProcessingInstructions = false };
        using var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
        using var reader = XmlReader.Create(stream, settings);
        return XDocument.Load(reader, LoadOptions.PreserveWhitespace);
    }

    private static XElement MainDescription(XDocument doc)
    {
        var rdf = doc.Descendants(Rdf + "RDF").FirstOrDefault();
        if (rdf is null)
        {
            rdf = new XElement(Rdf + "RDF", new XAttribute(XNamespace.Xmlns + "rdf", Rdf));
            (doc.Root ?? throw new XmlException("Empty XMP file.")).Add(rdf);
        }

        var description = rdf.Elements(Rdf + "Description").FirstOrDefault();
        if (description is null)
        {
            description = new XElement(Rdf + "Description", new XAttribute(Rdf + "about", string.Empty));
            rdf.Add(description);
        }

        return description;
    }

    /// <summary>Reads a simple property written either as an attribute or as an element of any rdf:Description.</summary>
    private static string? GetProperty(XDocument doc, XName name)
    {
        foreach (var d in doc.Descendants(Rdf + "Description"))
        {
            if (d.Attribute(name) is { } a)
            {
                return a.Value;
            }

            if (d.Element(name) is { } e)
            {
                return e.Value;
            }
        }

        return null;
    }

    /// <summary>
    /// Sets (or with a null value removes) a simple property wherever it already is, else as an attribute of the
    /// main description. <paramref name="mayChange"/> sees the current value and can refuse the change.
    /// </summary>
    private static void SetProperty(XDocument doc, XElement main, XName name, string? value, Func<string?, bool> mayChange)
    {
        var current = GetProperty(doc, name);
        if (!mayChange(current))
        {
            return;
        }

        var placed = false;
        foreach (var d in doc.Descendants(Rdf + "Description"))
        {
            if (d.Attribute(name) is { } a)
            {
                if (value is null)
                {
                    a.Remove();
                }
                else
                {
                    a.Value = value;
                    placed = true;
                }
            }

            foreach (var e in d.Elements(name).ToList())
            {
                if (value is null || placed)
                {
                    e.Remove();
                }
                else
                {
                    e.Value = value;
                    placed = true;
                }
            }
        }

        if (!placed && value is not null)
        {
            EnsurePrefix(main, name.Namespace);
            main.SetAttributeValue(name, value);
        }
    }

    private static void SetStackKeywords(XElement main, string? stackKeyword)
    {
        var doc = main.Document!;
        var subject = doc.Descendants(Dc + "subject").FirstOrDefault();
        var bag = subject?.Element(Rdf + "Bag");
        if (bag is not null)
        {
            foreach (var li in bag.Elements(Rdf + "li").Where(li => li.Value.StartsWith(StackKeywordPrefix, StringComparison.OrdinalIgnoreCase)).ToList())
            {
                li.Remove();
            }
        }

        if (stackKeyword is null)
        {
            if (bag is not null && !bag.Elements().Any())
            {
                subject!.Remove();
            }

            return;
        }

        if (bag is null)
        {
            EnsurePrefix(main, Dc);
            subject ??= new XElement(Dc + "subject");
            if (subject.Parent is null)
            {
                main.Add(subject);
            }

            bag = new XElement(Rdf + "Bag");
            subject.Add(bag);
        }

        bag.Add(new XElement(Rdf + "li", StackKeywordPrefix));
        bag.Add(new XElement(Rdf + "li", stackKeyword));
    }

    private static void EnsurePrefix(XElement element, XNamespace ns)
    {
        if (element.GetPrefixOfNamespace(ns) is not null)
        {
            return;
        }

        var prefix = ns == Xmp ? "xmp" : ns == Dc ? "dc" : ns == App ? "mcull" : null;
        if (prefix is not null && element.Attribute(XNamespace.Xmlns + prefix) is null)
        {
            element.SetAttributeValue(XNamespace.Xmlns + prefix, ns.NamespaceName);
        }
    }

    private static void SaveAtomic(XDocument doc, string path)
    {
        var dir = Path.GetDirectoryName(Path.GetFullPath(path))!;
        var temp = Path.Combine(dir, "." + Path.GetFileName(path) + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp");
        try
        {
            var settings = new XmlWriterSettings { Encoding = new UTF8Encoding(false), Indent = false, OmitXmlDeclaration = true };
            using (var stream = new FileStream(temp, FileMode.CreateNew, FileAccess.Write))
            using (var writer = XmlWriter.Create(stream, settings))
            {
                doc.Save(writer);
            }

            File.Move(temp, path, overwrite: true);
        }
        finally
        {
            if (File.Exists(temp))
            {
                File.Delete(temp);
            }
        }
    }

    private static void BackUp(string path, string? backupFolder)
    {
        if (backupFolder is null)
        {
            return;
        }

        var full = Path.GetFullPath(path);
        var hash = Convert.ToHexString(System.Security.Cryptography.SHA1.HashData(Encoding.UTF8.GetBytes(full.ToLowerInvariant())))[..12];
        var target = Path.Combine(backupFolder, $"{hash}-{Path.GetFileName(path)}");
        if (File.Exists(target))
        {
            // Keep the copy from before this app first touched the file.
            return;
        }

        Directory.CreateDirectory(backupFolder);
        File.Copy(full, target);
        File.WriteAllText(target + ".source.txt", full);
    }
}

/// <summary>Optional extras recorded in the sidecar besides the decision.</summary>
public sealed record SidecarExtras(double? Sharpness, string? Verdict, string? StackKeyword);
