using System.Diagnostics;
using System.Text;

namespace OvertimeCompiler;

public static class OcrEngine
{
    /// <summary>Run Tesseract CLI, return word boxes parsed from TSV output.</summary>
    public static List<WordBox> Run(string imagePath, AppConfig cfg, int psm)
    {
        var psi = new ProcessStartInfo(cfg.TesseractExe,
            $"\"{imagePath}\" stdout -l {cfg.OcrLanguage} --psm {psm} -c preserve_interword_spaces=1 tsv")
        { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false,
          CreateNoWindow = true, StandardOutputEncoding = Encoding.UTF8 };

        using var proc = Process.Start(psi) ?? throw new InvalidOperationException("Cannot start tesseract.");
        string output = proc.StandardOutput.ReadToEnd();
        proc.WaitForExit();
        if (proc.ExitCode != 0)
            throw new InvalidOperationException($"tesseract exit {proc.ExitCode}: {proc.StandardError.ReadToEnd()}");

        var words = new List<WordBox>();
        foreach (var raw in output.Split('\n'))
        {
            var f = raw.TrimEnd('\r').Split('\t');
            if (f.Length < 12 || f[0] != "5") continue;
            if (!double.TryParse(f[10], out double conf) || conf < 0) continue;
            string text = f[11].Trim();
            if (text.Length == 0) continue;
            if (int.TryParse(f[6], out int l) && int.TryParse(f[7], out int t) &&
                int.TryParse(f[8], out int w) && int.TryParse(f[9], out int h))
                words.Add(new WordBox(text, l, t, w, h));
        }
        return words;
    }

    /// <summary>Group words into visual lines by y-coordinate clustering.</summary>
    public static List<OcrLine> ToLines(List<WordBox> words)
    {
        var sorted = words.OrderBy(w => w.Top).ToList();
        var lines = new List<OcrLine>();
        int medianH = sorted.Select(w => w.Height).OrderBy(x => x).ElementAt(sorted.Count / 2);
        int tol = Math.Max(10, (int)(medianH * 0.6));
        foreach (var w in sorted)
        {
            var line = lines.LastOrDefault(l => Math.Abs(l.Top - w.Top) <= tol);
            if (line == null) { line = new OcrLine(w.Top); lines.Add(line); }
            line.Words.Add(w);
        }
        foreach (var l in lines) l.Words.Sort((a, b) => a.Left.CompareTo(b.Left));
        lines.Sort((a, b) => a.Top.CompareTo(b.Top));
        return lines;
    }
}