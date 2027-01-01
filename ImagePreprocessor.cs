using SixLabors.ImageSharp;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace OvertimeCompiler;

public static class ImagePreprocessor
{
    /// <summary>Grayscale -> Otsu binarize -> projection-profile deskew -> PNG.</summary>
    public static byte[] Process(byte[] renderedPng)
    {
        using var img = Image.Load<Rgba32>(renderedPng);
        img.Mutate(x => x.Grayscale(GrayscaleMode.Bt601));
        Binarize(img, OtsuThreshold(img));

        double angle = DetectDeskewAngle(img);
        if (Math.Abs(angle) > 0.05)
            // img.Mutate(x => x.Rotate((float)angle, Color.White));
            img.Mutate(x => x.BackgroundColor(Color.White).Rotate((float)angle));

        using var ms = new MemoryStream();
        img.SaveAsPng(ms);
        return ms.ToArray();
    }

    private static byte OtsuThreshold(Image<Rgba32> img)
    {
        var hist = new long[256];
        img.ProcessPixelRows(acc =>
        {
            for (int y = 0; y < acc.Height; y++)
            {
                var row = acc.GetRowSpan(y);
                foreach (var p in row) hist[p.R]++;
            }
        });
        long total = img.Width * (long)img.Height, sum = 0, sumB = 0, wB = 0;
        for (int i = 0; i < 256; i++) sum += i * hist[i];
        double bestVar = -1; byte bestT = 128;
        for (int t = 0; t < 256; t++)
        {
            wB += hist[t]; if (wB == 0) continue;
            long wF = total - wB; if (wF == 0) break;
            sumB += (long)t * hist[t];
            double mB = sumB / (double)wB, mF = (sum - sumB) / (double)wF;
            double bv = wB * (double)wF * (mB - mF) * (mB - mF);
            if (bv > bestVar) { bestVar = bv; bestT = (byte)t; }
        }
        return bestT;
    }

    private static void Binarize(Image<Rgba32> img, byte t)
    {
        img.ProcessPixelRows(acc =>
        {
            for (int y = 0; y < acc.Height; y++)
            {
                var row = acc.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                    row[x] = row[x].R < t ? Color.Black : Color.White;
            }
        });
    }

    /// <summary>Best rotation = angle maximizing variance of per-row ink counts.</summary>
    private static double DetectDeskewAngle(Image<Rgba32> bin)
    {
        using var small = bin.Clone(x => x.Resize(new ResizeOptions
        {
            Size = new Size(1000, Math.Max(1, (int)(1000.0 * bin.Height / bin.Width))),
            Sampler = KnownResamplers.NearestNeighbor
        }));

        double bestAngle = 0, bestVar = -1;
        for (double a = -5.0; a <= 5.01; a += 0.5) { using var r = small.Clone(x => x.BackgroundColor(Color.White).Rotate((float)a)); double v = RowInkVariance(r); if (v > bestVar) { bestVar = v; bestAngle = a; } }
        double refined = bestAngle; bestVar = -1;
        for (double a = bestAngle - 0.45; a <= bestAngle + 0.46; a += 0.1) { using var r = small.Clone(x => x.BackgroundColor(Color.White).Rotate((float)a)); double v = RowInkVariance(r); if (v > bestVar) { bestVar = v; refined = a; } }
        return refined;
    }

    private static double RowInkVariance(Image<Rgba32> img)
    {
        var counts = new double[img.Height];
        img.ProcessPixelRows(acc =>
        {
            for (int y = 0; y < acc.Height; y++)
            {
                var row = acc.GetRowSpan(y); long ink = 0;
                foreach (var p in row) if (p.R < 128) ink++;
                counts[y] = ink;
            }
        });
        double mean = counts.Average();
        return counts.Sum(c => (c - mean) * (c - mean)) / counts.Length;
    }
}