using MacroCull.Core.Decisions;
using MacroCull.Core.Grouping;

namespace MacroCull.App.Ui;

internal static class Style
{
    public static readonly Color Back = Color.FromArgb(36, 36, 36);
    public static readonly Color Panel = Color.FromArgb(44, 44, 44);
    public static readonly Color Selected = Color.FromArgb(0, 96, 168);
    public static readonly Color Text = Color.Gainsboro;
    public static readonly Color Dim = Color.FromArgb(150, 150, 150);
    public static readonly Color KeepColor = Color.FromArgb(70, 190, 90);
    public static readonly Color RejectColor = Color.FromArgb(220, 70, 60);
    public static readonly Color StarColor = Color.FromArgb(255, 200, 40);

    public static Color VerdictColor(Verdict verdict) => verdict switch
    {
        Verdict.Keeper or Verdict.StackFrame => KeepColor,
        Verdict.Alternate => Color.FromArgb(120, 170, 220),
        Verdict.Check => Color.FromArgb(230, 170, 50),
        Verdict.Blurry or Verdict.Misfire or Verdict.Duplicate or Verdict.OutsideSubject => RejectColor,
        _ => Dim,
    };

    public static string VerdictText(Verdict verdict) => verdict switch
    {
        Verdict.Keeper => "Keeper",
        Verdict.StackFrame => "Stack frame",
        Verdict.Alternate => "Alternate",
        Verdict.Neutral => "OK",
        Verdict.Check => "Check",
        Verdict.Blurry => "Blurry",
        Verdict.Misfire => "Misfire",
        Verdict.Duplicate => "Duplicate",
        Verdict.OutsideSubject => "Outside subject",
        _ => "Not checked yet",
    };

    public static string DecisionText(Decision d) => d.Pick switch
    {
        Pick.Keep => d.Stars > 0 ? $"Keep {new string('★', d.Stars)}" : "Keep",
        Pick.Reject => "Reject",
        _ => "Undecided",
    };
}
