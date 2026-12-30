using System.Globalization;

namespace ProjectFileTracker.Desktop;

/// <summary>The words and number formats the charts share, so that a tip, a chip and a label say the same thing.</summary>
public static class ChartText
{
    /// <summary>Dates are written the same on every PC: "14 Dec".</summary>
    public static readonly CultureInfo Words = CultureInfo.InvariantCulture;

    /// <summary>Within this many points of the plan a project is on plan; further off it is behind or ahead.</summary>
    public const double OnPlanBand = 5;

    /// <summary>"14 Dec".</summary>
    public static string Day(DateTime d) => d.ToString("d MMM", Words);

    /// <summary>"Mon 14 Dec".</summary>
    public static string WeekDay(DateTime d) => d.ToString("ddd d MMM", Words);

    /// <summary>"14 Dec 2026".</summary>
    public static string Date(DateTime d) => d.ToString("d MMM yyyy", Words);

    /// <summary>"38%".</summary>
    public static string Percent(double v) => Math.Round(v).ToString("0", Words) + "%";

    /// <summary>Hours as the app writes them: "6 小时 15 分钟", "4 小时 05 分钟", "45 min", "0 h".</summary>
    public static string Hours(double hours)
    {
        var minutes = (int)Math.Round(Math.Max(0, hours) * 60);
        if (minutes == 0) return "0 h";
        var (h, m) = (minutes / 60, minutes % 60);
        if (h == 0) return $"{m} 分钟";
        return m == 0 ? $"{h} h" : $"{h} 小时 {m:00} 分钟";
    }

    /// <summary>"Behind 8%" and the like, from done and planned percentages, with the words for a chip.</summary>
    public static (string Text, PlanTone Tone) PlanState(double done, double planned)
    {
        if (done <= 0 && planned <= 0) return ("未开始", PlanTone.NotStarted);
        var gap = Math.Round(done) - Math.Round(planned);
        if (gap <= -OnPlanBand) return ($"落后 {-gap:0}%", PlanTone.Behind);
        if (gap >= OnPlanBand) return ($"领先 {gap:0}%", PlanTone.Ahead);
        return ("按计划进行", PlanTone.OnPlan);
    }

    /// <summary>As above; with no plan (no milestone has a target date) it says "无计划".</summary>
    public static (string Text, PlanTone Tone) PlanState(double done, double? planned) =>
        planned is { } p ? PlanState(done, p) : ("无计划", PlanTone.NotStarted);

    /// <summary>The colour key of a plan state's text: orange behind, green ahead, grey otherwise.</summary>
    public static string ToneInk(PlanTone tone) => tone switch
    {
        PlanTone.Behind => "AccentDark",
        PlanTone.Ahead => "Ok",
        _ => "Muted"
    };

    /// <summary>"Reached 28 Nov 2026", "Due 20 Dec 2026", "Late, target 11 Dec 2026", "Target 4 Jan 2027".</summary>
    public static string Milestone(MilestoneMark state, DateTime date) => state switch
    {
        MilestoneMark.Reached => "已达成 " + Date(date),
        MilestoneMark.DueSoon => "Due " + Date(date),
        MilestoneMark.Late => "逾期，目标 " + Date(date),
        _ => "目标 " + Date(date)
    };

    /// <summary>The colour key of a milestone marker.</summary>
    public static string MarkKey(MilestoneMark state) => state switch
    {
        MilestoneMark.Reached => "Ink",
        MilestoneMark.DueSoon => "Soon",
        MilestoneMark.Late => "Accent",
        _ => "DotMid"
    };

    /// <summary>The colour key of text about a milestone: amber when due, orange when missed.</summary>
    public static string MarkInk(MilestoneMark state, string otherwise) => state switch
    {
        MilestoneMark.DueSoon => "WarnInk",
        MilestoneMark.Late => "AccentDark",
        _ => otherwise
    };
}
