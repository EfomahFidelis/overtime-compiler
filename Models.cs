namespace OvertimeCompiler;

public enum SheetKind { PerHour, PerDay, Training, Medical, Receipt, Ignore, Unknown }

/// <summary>A single OCR word with its bounding box (pixels at render DPI).</summary>
public sealed record WordBox(string Text, int Left, int Top, int Width, int Height)
{
    public int Right => Left + Width;
    public int Bottom => Top + Height;
    public int CenterX => Left + Width / 2;
    public string Norm => Text.Trim().ToUpperInvariant();
}

/// <summary>Words grouped into one visual line.</summary>
public sealed class OcrLine
{
    public int Top { get; }
    public List<WordBox> Words { get; } = new();
    public OcrLine(int top) => Top = top;
    public string Text => string.Join(' ', Words.Select(w => w.Text));
    public string NormText => Text.ToUpperInvariant();
}

public sealed class Employee
{
    public string Name = "";
    public string Id = "";
    public string JobTitle = "";
}

public sealed class MatchResult
{
    public Employee? Employee;
    public double Score;
    public string Method = "";
    public bool IsAlias;
}

/// <summary>One extracted overtime sheet (one PDF page).</summary>
public sealed class ExtractedRecord
{
    public required string File;
    public int Page;
	public Employee? Matched;
    public SheetKind Kind;
    public string SheetTypeTitle = "";      // original title as read from the sheet
    public string? SheetName;               // name exactly as OCR'd
    public string? Rank;
    public double? Weekday, Saturday, Sunday, PublicHoliday;
    public double? OvertimeDays, TrainingDays, MedicalDays;
    public Dictionary<DateTime, double> DateDays = new();
    public string Comment = "";
}

/// <summary>A row written to the Review_Log worksheet (same layout as Compiled_Overtime).</summary>
public sealed class ReviewEntry
{
    public string File = "";
    public string Category = "AES Overtime Sheet";   // col C
    public string SheetType = "";                    // col D
    public int Page;                                 // col E
    public string SheetName = "";                    // col F
    public string PayrollName = "";                  // col G
    public string EmpId = "";                        // col H
    public string JobTitle = "";                     // col I
    public string Comment = "";                      // col Q
}

public sealed class AppConfig
{
    public string PdfFolder { get; set; } = "";
    public string ExcelPath { get; set; } = "";
    public string OutputExcelPath { get; set; } = "";
    public string TargetSheet { get; set; } = "Empty";
    public string TesseractExe { get; set; } = "tesseract";
    public string OcrLanguage { get; set; } = "eng";
    public int RenderDpi { get; set; } = 300;
    public string? DateRangeStart { get; set; }
    public string? DateRangeEnd { get; set; }
    public double LowConfidenceThreshold { get; set; } = 0.85;
    public double NoMatchThreshold { get; set; } = 0.70;
}
