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
                rec.OvertimeDays = ExtractDayTotal(lines, "TOTAL NO OF OVERTIME DAYS");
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
        foreach (var line in lines)
        {
            for (int i = 0; i < line.Words.Count; i++)
            {
                var w = line.Words[i];
                string cleaned = Regex.Replace(w.Norm, "[^A-Z]", "");
                if (cleaned != label) continue;
                var right = line.Words.Skip(i + 1).Where(x => x.CenterX > w.Left + w.Width).ToList();
                if (right.Count == 0) return null;
                var picked = new List<WordBox>();
                for (int k = 0; k < right.Count; k++)
                {
                    if (k > 0 && right[k].Left - right[k - 1].Right > right[k].Height * 2.5) break;
                    picked.Add(right[k]);
                }
                string value = string.Join(" ", picked.Select(p => p.Text)).Trim();
                if (value.Length < 3) return null;
                string up = value.ToUpperInvariant();
                if (up.Contains("DEPARTMENT") || up.Contains("OVERTIME COMPENSATION") ||
                    up.Contains("LOCATION") || up.Contains("SIGN")) return null;
                return value;
            }
        }
        return null;
    }

    private static double?[] ExtractHourTotals(List<OcrLine> lines)
    {
        var result = new double?[] { 0, 0, 0, 0 };
        // var line = lines.FirstOrDefault(l => l.NormText.Contains("TOTAL") &&
        //     l.NormText.Contains("OVERTIME") && l.NormText.Contains("HOURS"));
        var line = lines.FirstOrDefault(l =>
            SheetClassifier.Compact(l.NormText).Contains("TOTALOVERTIMEHOURS"));
        if (line == null) return result;

        var headers = FindHourColumnCenters(lines);
        if (headers != null)
        {
            foreach (var w in line.Words)
                if (TryParseNumber(w.Text, out double v) && v >= 0 && v <= 744)
                    result[NearestColumn(headers, w.CenterX)] = ((result[NearestColumn(headers, w.CenterX)] ?? 0) + v);
        }
        else
        {
            var nums = line.Words.Where(w => TryParseNumber(w.Text, out double v) && v >= 0 && v <= 744).ToList();
            int startIdx = Math.Max(0, nums.Count - 4);
            for (int i = 0; i < Math.Min(4, nums.Count); i++)
            { TryParseNumber(nums[startIdx + i].Text, out double v); result[i] = v; }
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
        string t = raw.Trim().Trim(':').Replace('O', '0').Replace(',', '.');
        if (t.StartsWith(".")) t = "0" + t;
        if (t.EndsWith(".")) t += "0";
        return double.TryParse(t, System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out value);
    }
}