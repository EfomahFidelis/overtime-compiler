using System.Text.RegularExpressions;

namespace OvertimeCompiler;

public static class SheetClassifier
{
    private static readonly string[] IgnoreKws =
        ["LEAVE APPLICATION", "SAND EVACUATION", "TANK ENTERING", "BOILER ENTRY", "PENGASSAN NEC PEARLS 2026"];
    private static readonly string[] ReceiptKws =
        ["TREASURE CAR HIRE", "ALLI EXPRESS", "MOTOR OLA", "SURE CARE", "OMAS CAB", "KYC RIDE", "AVATAR CAR HIRE"];
    private static readonly string[] TrainingKws =
        ["CREW MEDICAL & COURSE TRAINING TIME SHEET", "CREW COURSE TRAINING TIME SHEET",
         "CREW TRAINING TIME SHEET", "TRAINING OVERTIME SHEETS"];
    private static readonly string[] PerDayMapKws =
        ["CREW UNION MEETING TIME SHEET", "ZONAL QUARTENARY DELEGATE CONFERENCE", "NEC MEETING"];

    /// <summary>Uppercase, letters and digits only. Kills spacing/punctuation differences from OCR.</summary>
    public static string Compact(string s) =>
        Regex.Replace(s.ToUpperInvariant(), "[^A-Z0-9]", "");

    public static (SheetKind Kind, string Title) Classify(List<OcrLine> lines)
    {
        // Titles live in the top ~40% of the page, but totals live at the bottom,
        // so keep both: top for titles, whole page for total anchors.
        var top = Compact(string.Join(" ", lines.Take(Math.Max(5, lines.Count * 2 / 5)).Select(l => l.NormText)));
        var all = Compact(string.Join(" ", lines.Select(l => l.NormText)));

        foreach (var kw in IgnoreKws) if (top.Contains(Compact(kw))) return (SheetKind.Ignore, kw);
        foreach (var kw in ReceiptKws) if (top.Contains(Compact(kw))) return (SheetKind.Receipt, kw);

        if (top.Contains("OVERTIMESHEETPERHOUR") || all.Contains("TOTALOVERTIMEHOURS"))
            return (SheetKind.PerHour, "OVERTIME SHEET PER HOUR");

        foreach (var kw in TrainingKws) if (top.Contains(Compact(kw))) return (SheetKind.Training, kw);
        if (top.Contains("CREWMEDICALTIMESHEET")) return (SheetKind.Medical, "CREW MEDICAL TIME SHEET");

        if (top.Contains("OVERTIMESHEETPERDAY") ||
            all.Contains("TOTALNOOFOVERTIMEDAYS") ||
            all.Contains("TOTALOVERTIMEDAYS"))
            return (SheetKind.PerDay, "OVERTIME SHEET PER DAY");

        foreach (var kw in PerDayMapKws) if (top.Contains(Compact(kw))) return (SheetKind.PerDay, kw);
        return (SheetKind.Unknown, "");
    }
}