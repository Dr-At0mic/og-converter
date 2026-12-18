using System;
using System.IO;
using System.Threading.Tasks;

namespace OgConverter.Services
{
    /// <summary>
    /// PDF → PowerPoint without Office or LibreOffice: every page is rendered at 192 DPI and put on its own slide as a
    /// full-slide picture. The deck looks exactly like the PDF; the text on the slides is not editable.
    /// </summary>
    public static class PdfToPptxService
    {
        public static async Task<string> ConvertAsync(string pdfPath, string targetPath, IProgress<double>? progress = null)
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "og-converter-pptx-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                progress?.Report(0.05);
                var pages = await PdfRenderService.RenderPagesToPngAsync(pdfPath,
                    (page, _) => Path.Combine(tempDir, $"page_{page:D3}.png"));
                if (pages.Count == 0) throw new InvalidOperationException("The PDF has no pages to render.");
                progress?.Report(0.7);

                await Task.Run(() => PptxWriter.CreateFromPngPages(pages, targetPath, Path.GetFileNameWithoutExtension(pdfPath)));
                progress?.Report(1);
                return targetPath;
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch { }
            }
        }
    }
}
