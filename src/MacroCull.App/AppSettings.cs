using System.ComponentModel;
using System.Text.Json;
using MacroCull.Core.Decisions;
using MacroCull.Core.FileOps;
using MacroCull.Core.Grouping;

namespace MacroCull.App;

/// <summary>User settings, saved as JSON in %LOCALAPPDATA%\MacroCullingAssistant\settings.json.</summary>
internal sealed class AppSettings
{
    private static string FilePath => Path.Combine(AppInfo.DataFolder, "settings.json");

    [Category("1. Grouping"), DisplayName("Burst gap (seconds)"),
     Description("Frames this close together always count as one burst. Takes effect the next time a folder is opened.")]
    public double BurstGapSeconds { get; set; } = 1.0;

    [Category("1. Grouping"), DisplayName("Same-scene gap (seconds)"),
     Description("Frames up to this far apart are grouped when they show the same scene (handheld macro, one shot at a time).")]
    public double SameSceneGapSeconds { get; set; } = 10;

    [Category("1. Grouping"), DisplayName("Focus bracketing gap (seconds)"),
     Description("Frames shot with the camera's focus bracketing stay together up to this far apart (flash recycle time).")]
    public double BracketingGapSeconds { get; set; } = 30;

    [Category("1. Grouping"), DisplayName("Same-scene likeness (0-1)"),
     Description("How alike two frames must look to count as the same scene. Lower groups more eagerly.")]
    public double SameSceneSimilarity { get; set; } = 0.80;

    [Category("2. Sharpness"), DisplayName("Sharp single shot score"),
     Description("Score (0-100) a single shot needs to be suggested as a keeper.")]
    public double SharpScore { get; set; } = 45;

    [Category("2. Sharpness"), DisplayName("Blurry score"),
     Description("Below this score (0-100) a frame is called blurry whatever else is in its group.")]
    public double BlurryScore { get; set; } = 22;

    [Category("2. Sharpness"), DisplayName("Burst: blurry below share of best"),
     Description("In a burst, frames below this share of the best frame's sharpness are called blurry (0-1).")]
    public double BurstBlurryShare { get; set; } = 0.65;

    [Category("2. Sharpness"), DisplayName("Burst: alternate above share of best"),
     Description("In a burst, frames at or above this share of the best are marked as nearly as good (0-1).")]
    public double BurstAlternateShare { get; set; } = 0.92;

    [Category("3. Saving decisions"), DisplayName("Keep label"),
     Description("Colour label written for kept frames (Lightroom and Bridge read \"Green\"). If you leave it empty, only stars mark a keep, so give keeps at least one star.")]
    public string KeepLabel { get; set; } = "Green";

    [Category("3. Saving decisions"), DisplayName("Stars for a keep"),
     Description("Stars given to a kept frame that you have not starred (0-5). 0 writes no stars.")]
    public int DefaultKeepStars { get; set; }

    [Category("3. Saving decisions"), DisplayName("Also write darktable sidecars"),
     Description("Also write IMG_1234.CR3.xmp, the name darktable and digiKam read. An existing one is always updated.")]
    public bool WriteDarktableSidecar { get; set; }

    [Category("3. Saving decisions"), DisplayName("Tag focus stacks"),
     Description("Add the keywords \"focus stack\" and \"focus stack <date time>\" to frames of a focus stack.")]
    public bool TagFocusStacks { get; set; } = true;

    [Category("4. Review"), DisplayName("Move on after a decision"),
     Description("Go to the next frame after Keep, Reject or a star rating.")]
    public bool AutoAdvance { get; set; } = true;

    [Category("4. Review"), DisplayName("Include subfolders"),
     Description("Look in subfolders too (memory cards keep photos in DCIM\\100CANON and similar).")]
    public bool IncludeSubfolders { get; set; } = true;

    [Browsable(false)]
    public string? LastFolder { get; set; }

    [Browsable(false)]
    public string? ExportFolder { get; set; }

    [Browsable(false)]
    public bool ExportRaw { get; set; } = true;

    [Browsable(false)]
    public bool ExportJpeg { get; set; } = true;

    [Browsable(false)]
    public bool ExportSidecars { get; set; } = true;

    [Browsable(false)]
    public bool ExportStackSubfolders { get; set; } = true;

    public GroupingSettings ToGrouping() => new()
    {
        BurstGapSeconds = Math.Max(0, BurstGapSeconds),
        SameSceneGapSeconds = Math.Max(0, SameSceneGapSeconds),
        BracketingGapSeconds = Math.Max(0, BracketingGapSeconds),
        SameSceneSimilarity = Math.Clamp(SameSceneSimilarity, 0, 1),
        SharpScore = Math.Clamp(SharpScore, 0, 100),
        BlurryScore = Math.Clamp(BlurryScore, 0, 100),
        BurstBlurryShare = Math.Clamp(BurstBlurryShare, 0, 1),
        BurstAlternateShare = Math.Clamp(BurstAlternateShare, 0, 1),
    };

    public SidecarOptions ToSidecar() => new()
    {
        KeepLabel = KeepLabel?.Trim() ?? string.Empty,
        DefaultKeepStars = Math.Clamp(DefaultKeepStars, 0, 5),
        WriteDarktableSidecar = WriteDarktableSidecar,
        TagFocusStacks = TagFocusStacks,
        BackupFolder = Path.Combine(AppInfo.DataFolder, "sidecar-backups"),
    };

    public ExportOptions ToExport() => new()
    {
        IncludeRaw = ExportRaw,
        IncludeJpeg = ExportJpeg,
        IncludeSidecars = ExportSidecars,
        StackSubfolders = ExportStackSubfolders,
    };

    public static AppSettings Load()
    {
        try
        {
            if (File.Exists(FilePath))
            {
                return JsonSerializer.Deserialize<AppSettings>(File.ReadAllText(FilePath)) ?? new AppSettings();
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException)
        {
            // Fall back to defaults.
        }

        return new AppSettings();
    }

    public void Save()
    {
        try
        {
            Directory.CreateDirectory(AppInfo.DataFolder);
            File.WriteAllText(FilePath, JsonSerializer.Serialize(this, new JsonSerializerOptions { WriteIndented = true }));
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            // Settings are a convenience; failing to save them is not worth interrupting the user.
        }
    }

    public AppSettings Clone() => JsonSerializer.Deserialize<AppSettings>(JsonSerializer.Serialize(this))!;
}
