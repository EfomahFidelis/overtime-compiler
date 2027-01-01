using ClosedXML.Excel;

namespace OvertimeCompiler;

public sealed class ExcelService
{
    private readonly string _path;
    public List<Employee> Employees = new();
    public Dictionary<string, string> Aliases = new();

    public ExcelService(string path) { _path = path; }

    public void LoadLookups()
    {
        using var wb = new XLWorkbook(_path);
        var emp = wb.Worksheet("Emp_List");
        for (int r = 2; !emp.Cell(r, 2).IsEmpty(); r++)
            Employees.Add(new Employee
            { Name = emp.Cell(r, 2).GetString().Trim(), Id = emp.Cell(r, 3).GetString().Trim(),
              JobTitle = emp.Cell(r, 4).GetString().Trim() });

        var al = wb.Worksheets.FirstOrDefault(w => w.Name == "Name_Aliases");
        if (al != null)
            for (int r = 2; !al.Cell(r, 1).IsEmpty() && !al.Cell(r, 2).IsEmpty(); r++)
                Aliases[al.Cell(r, 1).GetString().Trim()] = al.Cell(r, 2).GetString().Trim();
    }

    public void WriteResults(List<ExtractedRecord> records, List<ReviewEntry> reviews, AppConfig cfg)
    {
        using var wb = new XLWorkbook(_path);
        var ws = wb.Worksheet(cfg.TargetSheet);

        int headerRow = 1;
        while (headerRow <= 20 && ws.Cell(headerRow, 4).GetString().Trim().ToUpperInvariant() != "SHEET TYPE") headerRow++;
        int start = headerRow + 1;
        var lastUsed = ws.LastRowUsed()?.RowNumber() ?? headerRow;
        if (lastUsed >= start) ws.Range(start, 1, lastUsed, 17).Clear();

        int row = start, sn = 1;
        foreach (var rec in records)
        {
            if (rec.Kind == SheetKind.Ignore) continue;
            ws.Cell(row, 1).Value = sn++;
            ws.Cell(row, 2).Value = rec.File;
            ws.Cell(row, 3).Value = rec.Kind == SheetKind.Receipt ? "RECEIPT" : "AES Overtime Sheet";
            ws.Cell(row, 4).Value = rec.SheetTypeTitle;
            ws.Cell(row, 5).Value = rec.Page;
            if (rec.SheetName != null) ws.Cell(row, 6).Value = rec.SheetName;
            if (rec.Matched != null)
            { ws.Cell(row, 7).Value = rec.Matched.Name; ws.Cell(row, 8).Value = rec.Matched.Id; ws.Cell(row, 9).Value = rec.Matched.JobTitle; }
            if (rec.Weekday != null) ws.Cell(row, 10).Value = rec.Weekday.Value;
            if (rec.Saturday != null) ws.Cell(row, 11).Value = rec.Saturday.Value;
            if (rec.Sunday != null) ws.Cell(row, 12).Value = rec.Sunday.Value;
            if (rec.PublicHoliday != null) ws.Cell(row, 13).Value = rec.PublicHoliday.Value;
            if (rec.OvertimeDays != null) ws.Cell(row, 14).Value = rec.OvertimeDays.Value;
            if (rec.TrainingDays != null) ws.Cell(row, 15).Value = rec.TrainingDays.Value;
            if (rec.MedicalDays != null) ws.Cell(row, 16).Value = rec.MedicalDays.Value;
            if (!string.IsNullOrEmpty(rec.Comment)) ws.Cell(row, 17).Value = rec.Comment;
            row++;
        }

        int totals = row;
        for (int c = 10; c <= 16; c++)
        {
            ws.Cell(totals, c).FormulaA1 = $"SUM({ws.Cell(start, c).Address}:{ws.Cell(totals - 1, c).Address})";
            ws.Cell(2, c).FormulaA1 = $"={ws.Cell(totals, c).Address}";
        }

        // ---- Review_Log: same layout as Compiled_Overtime ----
        var rl = wb.Worksheets.FirstOrDefault(w => w.Name == "Review_Log") ?? wb.Worksheets.Add("Review_Log");
        string[] h = ["S/N","File","","SHEET TYPE","PAGE","SHEET NAME","PAYROLL NAME","EMP ID","JOB TITLE",
                      "Weekday","Saturday","Sunday","Public Holiday","OVERTIME PER DAY","TRAINING","MEDICAL","Comments"];
        if (rl.Cell(3, 4).GetString().Trim().ToUpperInvariant() != "SHEET TYPE")
            for (int c = 1; c <= 17; c++) if (h[c - 1] != "") rl.Cell(3, c).Value = h[c - 1];

        int rr = 4;
        while (!rl.Cell(rr, 1).IsEmpty() || !rl.Cell(rr, 2).IsEmpty()) rr++;
        foreach (var v in reviews)
        {
            rl.Cell(rr, 1).Value = rr - 3;
            rl.Cell(rr, 2).Value = v.File;
            rl.Cell(rr, 3).Value = v.Category;
            rl.Cell(rr, 4).Value = v.SheetType;
            rl.Cell(rr, 5).Value = v.Page;
            if (v.SheetName != "") rl.Cell(rr, 6).Value = v.SheetName;
            if (v.PayrollName != "") rl.Cell(rr, 7).Value = v.PayrollName;
            if (v.EmpId != "") rl.Cell(rr, 8).Value = v.EmpId;
            if (v.JobTitle != "") rl.Cell(rr, 9).Value = v.JobTitle;
            rl.Cell(rr, 17).Value = v.Comment;
            rr++;
        }

        wb.SaveAs(cfg.OutputExcelPath);
    }
}