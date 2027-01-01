using System.Text.RegularExpressions;

namespace OvertimeCompiler;

public static class SheetExtractor
{
    private static readonly Regex DateRx = new(@"^(\d{1,2})[./-](\d{1,2})[./-](\d{2,4})$", RegexOptions.Compiled);
    private static readonly Regex TimeRx = new(@"^\d{1,2}[:.]\d{2}$", RegexOptions.Compiled);

    public static ExtractedRecord Extract(string file, int pageNo, List<OcrLine> lines, (SheetKind Kind, string Title) cls)
    {
        var rec = new ExtractedRecord { File = file, Page = pageNo, Kind = cls.Kind, SheetTypeTitle = cls.Title };
        rec.SheetName = ExtractFieldAfterLabel(lines, "NAME");
        rec.Rank = ExtractFieldAfterLabel(lines, "RANK");

        switch (cls.Kind)
        {
            case SheetKind.PerHour:
                var h = ExtractHourTotals(lines);
                rec.Weekday = h[0]; rec.Saturday = h[1]; rec.Sunday = h[2]; rec.PublicHoliday = h[3];
                break;
            case SheetKind.PerDay:
                rec.OvertimeDays = ExtractDayTotal(lines, "NO OF OVERTIME DAYS");
                break;
            case SheetKind.Training:
                rec.TrainingDays = ExtractDayTotal(lines, "TOTAL NUMBER OF DAYS");
                break;
            case SheetKind.Medical:
                rec.MedicalDays = ExtractDayTotal(lines, "TOTAL NUMBER OF DAYS");
                break;
        }
        ExtractDateDays(rec, lines);
        return rec;
    }

private static string? ExtractFieldAfterLabel(List<OcrLine> lines, string label)
{
    var stopWords = new HashSet<string>
        { "OVERTIME", "DEPARTMENT", "LOCATION", "SIGN", "EXTRA", "COMPENSATION" };

    foreach (var line in lines)
    {
        for (int i = 0; i < line.Words.Count; i++)
        {
            var w = line.Words[i];
            string cleaned = Regex.Replace(w.Norm, "[^A-Z]", "");
            if (cleaned != label) continue;

            // Words to the right, skipping punctuation-only words like "|" or "["
            var right = line.Words.Skip(i + 1)
                .Where(x => x.CenterX > w.Left + w.Width)
                .Where(x => Regex.IsMatch(x.Text, "[A-Za-z]"))
                .ToList();

            var picked = new List<WordBox>();
            foreach (var x in right)
            {
                string xc = Regex.Replace(x.Norm, "[^A-Z]", "");
                if (stopWords.Contains(xc)) break;
                if (picked.Count > 0 &&
                    x.Left - picked[^1].Right > x.Height * 2.5) break;
                picked.Add(x);
                if (picked.Count >= 4) break;   // names/ranks are short
            }

            string value = string.Join(" ", picked.Select(p => p.Text)).Trim();
            value = Regex.Replace(value, @"^[^A-Za-z]+|[^A-Za-z]+$", "");
            if (value.Length < 3) continue;     // keep searching, do not give up
            return value;
        }
    }
    return null;
}

private static double?[] ExtractHourTotals(List<OcrLine> lines)
{
    var result = new double?[4];   // null = not found, not zero

    // The raw hours sit on the "Total No of Overtime Hours" row.
    // OCR mangles it, e.g. "Townoofoverimenious 4hrs ... oo | oo | 20 | oo | Naira",
    // so match on NOOF + HRS/HOURS in the lower half of the page.
    var line = lines.Skip(lines.Count / 2).FirstOrDefault(l =>
    {
        string c = SheetClassifier.Compact(l.NormText);
        return c.Contains("NOOF") && (c.Contains("HOURS") || c.Contains("HRS"));
    });
    if (line == null) return result;

    var nums = line.Words
        .Where(w => TryParseTotalNumber(w.Text, out double v) && v >= 0 && v <= 744)
        .ToList();

    var headers = FindHourColumnCenters(lines);
    if (headers != null)
    {
        foreach (var w in nums)
        {
            TryParseTotalNumber(w.Text, out double v);
            result[NearestColumn(headers, w.CenterX)] = v;
        }
    }
    else
    {
        int startIdx = Math.Max(0, nums.Count - 4);
        for (int i = 0; i < Math.Min(4, nums.Count); i++)
        { TryParseTotalNumber(nums[startIdx + i].Text, out double v); result[i] = v; }
    }
    return result;
}

    private static double?[]? FindHourColumnCenters(List<OcrLine> lines)
    {
        double? wd = null, sa = null, su = null, ph = null;
        foreach (var l in lines.Take(Math.Max(5, lines.Count * 2 / 5)))
            for (int i = 0; i < l.Words.Count; i++)
            {
                var t = l.Words[i].Norm;
                if (t == "WEEKDAY") wd ??= l.Words[i].CenterX;
                else if (t == "SATURDAY") sa ??= l.Words[i].CenterX;
                else if (t == "SUNDAY") su ??= l.Words[i].CenterX;
                else if (t == "PUBLIC" && i + 1 < l.Words.Count) ph ??= l.Words[i].CenterX;
            }
        return (wd != null && sa != null && su != null && ph != null) ? new double?[] { wd, sa, su, ph } : null;
    }

    private static int NearestColumn(double?[] headers, int x)
    {
        int best = 0; double bestDist = double.MaxValue;
        for (int i = 0; i < 4; i++)
        { double d = Math.Abs((headers[i] ?? 0) - x); if (d < bestDist) { bestDist = d; best = i; } }
        return best;
    }

    private static double? ExtractDayTotal(List<OcrLine> lines, string anchor)
    {
        foreach (var l in lines)
        {
            if (!SheetClassifier.Compact(l.NormText).Contains(SheetClassifier.Compact(anchor))) continue;
            var cands = new List<(double v, int x)>();
            foreach (var w in l.Words)
                if (TryParseNumber(w.Text, out double v) && v >= 0 && v <= 31)
                    cands.Add((v, w.CenterX));
            if (cands.Count == 0)   // total fused into anchor text e.g. "DAYS 14"
                foreach (Match m in Regex.Matches(l.NormText, @"\d+(?:[.,]\d+)?"))
                    if (TryParseNumber(m.Value, out double v) && v >= 0 && v <= 31)
                        cands.Add((v, int.MaxValue));
            if (cands.Count == 0) continue;
            int? dayX = FindDayColumnCenter(lines);
            return dayX != null
                ? cands.OrderBy(c => Math.Abs(c.x - dayX.Value)).First().v
                : cands.Last().v;
        }
        return null;
    }

    private static int? FindDayColumnCenter(List<OcrLine> lines)
    {
        foreach (var l in lines.Take(Math.Max(5, lines.Count * 2 / 5)))
            for (int i = 1; i < l.Words.Count - 1; i++)
                if (l.Words[i].Norm is "DAYS" or "DAY")
                    return l.Words[i].CenterX;
        return null;
    }

    private static void ExtractDateDays(ExtractedRecord rec, List<OcrLine> lines)
    {
        foreach (var l in lines)
        {
            if (l.Words.Count == 0) continue;
            var m = DateRx.Match(l.Words[0].Norm.Replace("O", "0"));
            if (!m.Success) continue;
            int y = int.Parse(m.Groups[3].Value); if (y < 100) y += 2000;
            if (!DateTime.TryParse($"{m.Groups[1].Value}/{m.Groups[2].Value}/{y}", out var dt)) continue;
            double dayVal = 0;
            foreach (var w in l.Words.Skip(1))
                if (TryParseNumber(w.Text, out double v) && !TimeRx.IsMatch(w.Text.Trim()))
                { dayVal = v; break; }
            rec.DateDays[dt] = dayVal;
        }
    }

    public static bool TryParseNumber(string raw, out double value)
    {
        string t = raw.Trim().Trim(':').Replace('O', '0').Replace('o', '0').Replace(',', '.');
        if (t.StartsWith(".")) t = "0" + t;
        if (t.EndsWith(".")) t += "0";
        return double.TryParse(t, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out value);
    }

    /// <summary>
    /// Totals on the sheet are always printed with one decimal, e.g. 2.0.
    /// OCR often drops the dot, giving "20", or reads 0.0 as "oo".
    /// </summary>
    private static bool TryParseTotalNumber(string raw, out double value)
    {
        value = 0;
        string t = raw.Trim().Trim(':', '|', '[', ']');
        if (!Regex.IsMatch(t, @"^[0-9Oo]+(\.[0-9Oo]+)?$")) return false;
        if (!TryParseNumber(t, out value)) return false;
        // No decimal point and ends in 0, e.g. "20" or "100": dot was dropped
        if (!t.Contains('.') && value >= 10 && value % 10 == 0)
            value /= 10.0;
        return true;
    }



}