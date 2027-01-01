using System.Text.Json;

namespace OvertimeCompiler;

public static class Program
{
    public static int Main()
    {
        var cfg = JsonSerializer.Deserialize<AppConfig>(
            File.ReadAllText("appsettings.json"),
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true }) ?? new AppConfig();

        var excel = new ExcelService(cfg.ExcelPath);
        excel.LoadLookups();
        var matcher = new NameMatcher(excel.Employees, excel.Aliases);

        var records = new List<ExtractedRecord>();
        var reviews = new List<ReviewEntry>();

        foreach (var pdf in Directory.GetFiles(cfg.PdfFolder, "*.pdf").OrderBy(p => p))
        {
            string fileTag = "File_" + Path.GetFileNameWithoutExtension(pdf)
                .Replace("MSD_FM7704_AES_OVERTIME_SHEET_", "").Replace("_2026", "");
            int page = 0;
            while (true)
            {
                    byte[] rendered;
                    try { rendered = PdfRenderer.RenderPage(pdf, page, cfg.RenderDpi); }
                    catch (Exception ex)
                    {
                        if (page == 0)
                            Console.WriteLine($"RENDER FAILED {Path.GetFileName(pdf)}: {ex.GetType().Name}: {ex.Message}");
                        break;                    // past the last page
                    }
                    page++;

                string png = Path.Combine(Path.GetTempPath(), $"ot_{Guid.NewGuid():N}.png");
                try
                {
                   File.WriteAllBytes(png, rendered); // BYPASS TEST: was ImagePreprocessor.Process(rendered)
                    var words = OcrEngine.Run(png, cfg, psm: 6);
                    var lines = OcrEngine.ToLines(words);
                    var cls = SheetClassifier.Classify(lines);

                    // DEBUGGING BLOCK
                    if (fileTag.Contains("Week_49") && (page == 2 || page == 4))
                    {
                       Console.WriteLine($"--- DEBUG {fileTag} p{page}: {words.Count} words, {lines.Count} lines ---");
                       foreach (var l in lines)
                            Console.WriteLine($"  [{l.Top}] {l.Text}");
                        Console.WriteLine("--- END DEBUG ---");
                    }

                    if (cls.Kind == SheetKind.Unknown)   // retry with single-column mode
                    {
                        words = OcrEngine.Run(png, cfg, psm: 4);
                        lines = OcrEngine.ToLines(words);
                        cls = SheetClassifier.Classify(lines);
                    }

                    var rec = SheetExtractor.Extract(fileTag, page, lines, cls);
                    Enrich(rec, matcher, cfg, reviews);
                    records.Add(rec);

                    // DEBUGGING BLOCK
                    Console.WriteLine($"{fileTag} p{page}: {cls.Kind,-8} {rec.SheetName ?? "-"} | " +
                            $"WD={rec.Weekday} SA={rec.Saturday} SU={rec.Sunday} PH={rec.PublicHoliday} " +
                            $"OTD={rec.OvertimeDays} TR={rec.TrainingDays} MED={rec.MedicalDays}");
                }
                catch (Exception ex)
                {
                    reviews.Add(new ReviewEntry { File = fileTag, SheetType = "PROCESSING ERROR",
                        Page = page, Comment = ex.Message });
                }
                finally { try { File.Delete(png); } catch { } }
            }
        }

        ValidateDateRanges(records, reviews, cfg);
        excel.WriteResults(records, reviews, cfg);
        Console.WriteLine($"Done: {records.Count} sheets, {reviews.Count} review items -> {cfg.OutputExcelPath}");
        return 0;
    }

    private static void Enrich(ExtractedRecord rec, NameMatcher matcher, AppConfig cfg, List<ReviewEntry> reviews)
    {
        switch (rec.Kind)
        {
            case SheetKind.Receipt:
                rec.Comment = "Believed receipt - no name lookup performed; please review and confirm.";
                reviews.Add(new ReviewEntry { File = rec.File, Category = "RECEIPT", SheetType = rec.SheetTypeTitle,
                    Page = rec.Page, Comment = rec.Comment });
                break;
            case SheetKind.Unknown:
                reviews.Add(new ReviewEntry { File = rec.File, SheetType = "UNKNOWN SHEET TYPE", Page = rec.Page,
                    Comment = "Page could not be classified; review manually." });
                break;
            case SheetKind.Ignore:
                break;
            default:
                var m = matcher.Match(rec.SheetName);
                if (m.Employee == null || m.Score < cfg.NoMatchThreshold)
                {
                    rec.Comment = "No Emp_List match found - PAYROLL NAME / EMP ID / JOB TITLE left blank.";
                    reviews.Add(new ReviewEntry { File = rec.File, SheetType = rec.SheetTypeTitle, Page = rec.Page,
                        SheetName = rec.SheetName ?? "", Comment = rec.Comment });
                }
                else
                {
                    rec.Matched = m.Employee;
                    if (m.Method == "fuzzy" && m.Score < cfg.LowConfidenceThreshold)
                    {
                        rec.Comment = $"Low-confidence match ({m.Score:0.00}, {m.Method}) - please verify.";
                        reviews.Add(new ReviewEntry { File = rec.File, SheetType = rec.SheetTypeTitle, Page = rec.Page,
                            SheetName = rec.SheetName ?? "", PayrollName = m.Employee.Name, EmpId = m.Employee.Id,
                            JobTitle = m.Employee.JobTitle, Comment = rec.Comment });
                    }
                }
                break;
        }
    }

    private static void ValidateDateRanges(List<ExtractedRecord> records, List<ReviewEntry> reviews, AppConfig cfg)
    {
        DateTime? cfgStart = DateTime.TryParse(cfg.DateRangeStart, out var s) ? s : null;
        DateTime? cfgEnd = DateTime.TryParse(cfg.DateRangeEnd, out var e) ? e : null;

        foreach (var fileGroup in records.Where(r => r.DateDays.Count > 0).GroupBy(r => r.File))
        {
            var gs = cfgStart ?? MostCommonWindowStart(fileGroup.SelectMany(r => r.DateDays.Keys));
            var ge = cfgEnd ?? gs.AddMonths(1).AddDays(-1);
            foreach (var rec in fileGroup)
                foreach (var dt in rec.DateDays.Keys)
                    if (dt < gs || dt > ge)
                        reviews.Add(new ReviewEntry { File = rec.File, SheetType = rec.SheetTypeTitle, Page = rec.Page,
                            SheetName = rec.SheetName ?? "",
                            Comment = $"Date out of range ({dt:dd/MM/yyyy}); expected {gs:dd/MM/yyyy} - {ge:dd/MM/yyyy}." });
        }
    }

    /// <summary>Payroll window = 22nd of previous month to 21st of current month.</summary>
    private static DateTime MostCommonWindowStart(IEnumerable<DateTime> dates)
    {
        return dates.Select(d => d.Day >= 22
            ? new DateTime(d.Year, d.Month, 22)
            : new DateTime(d.Year, d.Month, 22).AddMonths(-1))
            .GroupBy(w => w).OrderByDescending(g => g.Count()).First().Key;
    }
}