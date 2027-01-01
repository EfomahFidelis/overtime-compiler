using PDFtoImage;
using SkiaSharp;

namespace OvertimeCompiler;

public static class PdfRenderer
{
    /// <summary>Render one PDF page to PNG bytes via PDFium. Throws past the last page.</summary>
    public static byte[] RenderPage(string pdfPath, int page, int dpi)
    {
        using var pdf = File.OpenRead(pdfPath);
        using var bmp = Conversion.ToImage(
            pdf,
            page,
            password: null,
            options: new RenderOptions { Dpi = dpi });
        using var ms = new MemoryStream();
        bmp.Encode(ms, SKEncodedImageFormat.Png, 100);
        return ms.ToArray();
    }
}