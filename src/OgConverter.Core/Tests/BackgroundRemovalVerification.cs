using System;
using System.IO;
using System.Threading.Tasks;
using OgConverter.Models;
using OgConverter.Services;

namespace OgConverter.Tests
{
    /// <summary>
    /// Remove Background: a red ellipse on white must come out as a PNG of the same size with a transparent corner
    /// and an opaque centre. The network is deterministic, so this checks the whole path (decode, mask, alpha, encode).
    /// </summary>
    public static class BackgroundRemovalVerification
    {
        public static async Task RunAsync(ConversionEngine engine, AppSettings settings, string tempDir)
        {
            Console.WriteLine("[20b] Background removal");

            string source = Path.Combine(tempDir, "cutout_input.png");
            CreateSubject(source);

            // The image Tools wheel offers it
            if (!FormatRegistry.GetWheelItems(source, WheelMode.Tools).Exists(x => x.Id == BackgroundRemovalService.ToolId))
                throw new Exception("Remove Background is missing from the image Tools wheel");

            var item = new WheelItem
            {
                Id = BackgroundRemovalService.ToolId,
                Title = "Remove Background",
                Mode = WheelMode.Tools
            };
            var job = await engine.ExecuteAsync(source, item, settings);
            Console.WriteLine($"     Subject cut out: Success={job.IsSuccess}, Target={Path.GetFileName(job.TargetPath)}, Size={job.ConvertedSizeBytes} bytes");
            if (!job.IsSuccess) throw new Exception($"Background removal failed: {job.ErrorMessage}");
            if (!File.Exists(job.TargetPath)) throw new Exception("No cutout was written");
            if (!string.Equals(Path.GetExtension(job.TargetPath), ".png", StringComparison.OrdinalIgnoreCase))
                throw new Exception($"A cutout must be a PNG, not {Path.GetExtension(job.TargetPath)}");

            var loaded = ImageCodec.TryLoad(job.TargetPath, applyOrientation: false, maxDimension: 0)
                ?? throw new Exception("The cutout can't be read");
            if (!loaded.HasAlpha) throw new Exception("The cutout has no transparency");

            var cutout = Platform.Images.ToBgra(loaded.Bitmap);
            if (cutout.Width != 240 || cutout.Height != 160)
                throw new Exception($"The cutout is {cutout.Width}×{cutout.Height}, expected 240×160");

            int min = 255, max = 0;
            for (int i = 3; i < cutout.Pixels.Length; i += 4)
            {
                int a = cutout.Pixels[i];
                if (a < min) min = a;
                if (a > max) max = a;
            }

            int Alpha(int x, int y) => cutout.Pixels[(y * cutout.Width + x) * 4 + 3];
            int centre = Alpha(cutout.Width / 2, cutout.Height / 2);
            int corner = Math.Max(
                Math.Max(Alpha(2, 2), Alpha(cutout.Width - 3, 2)),
                Math.Max(Alpha(2, cutout.Height - 3), Alpha(cutout.Width - 3, cutout.Height - 3)));

            Console.WriteLine($"     Alpha: corners ≤ {corner}, centre {centre}, range {min}–{max}");
            if (corner > 40) throw new Exception($"The background wasn't removed (corner alpha {corner})");
            if (centre < 215) throw new Exception($"The subject was cut away (centre alpha {centre})");
            if (min > 32) throw new Exception($"Nothing became transparent (minimum alpha {min})");
            if (max < 224) throw new Exception($"The subject is see-through (maximum alpha {max})");
            if (centre <= corner + 100) throw new Exception("The cutout doesn't separate subject from background");

            // Parts that were already transparent stay that way, even inside the subject
            string holed = Path.Combine(tempDir, "cutout_hole.png");
            CreateSubject(holed, hole: true);
            var holeJob = await engine.ExecuteAsync(holed, item, settings);
            if (!holeJob.IsSuccess) throw new Exception($"Background removal failed on a transparent picture: {holeJob.ErrorMessage}");
            var holeResult = Platform.Images.ToBgra((ImageCodec.TryLoad(holeJob.TargetPath, applyOrientation: false, maxDimension: 0)
                ?? throw new Exception("The cutout of a transparent picture can't be read")).Bitmap);
            int holeAlpha = holeResult.Pixels[(80 * holeResult.Width + 120) * 4 + 3], besideHole = holeResult.Pixels[(80 * holeResult.Width + 70) * 4 + 3];
            Console.WriteLine($"     Transparent picture: hole alpha {holeAlpha}, subject alpha {besideHole}");
            if (holeAlpha != 0) throw new Exception($"A transparent hole was filled in (alpha {holeAlpha})");
            if (besideHole < 215) throw new Exception($"The subject of a transparent picture was cut away (alpha {besideHole})");

            // The source itself is never modified
            if (!File.Exists(source) || new FileInfo(source).Length == 0) throw new Exception("The source picture was changed");
        }

        /// <summary>A dark red ellipse on white: a clear salient object the network segments the same way every run.</summary>
        private static void CreateSubject(string path, bool hole = false)
        {
            const int width = 240, height = 160;
            var pixels = new byte[width * height * 4];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    int i = (y * width + x) * 4;
                    double dx = (x - width / 2.0) / 90.0;
                    double dy = (y - height / 2.0) / 65.0;
                    bool subject = dx * dx + dy * dy <= 1.0;
                    pixels[i] = subject ? (byte)30 : (byte)255;      // B
                    pixels[i + 1] = subject ? (byte)30 : (byte)255;  // G
                    pixels[i + 2] = subject ? (byte)200 : (byte)255; // R
                    pixels[i + 3] = 255;
                    // Fully transparent, with black hidden behind it, as most editors save it
                    if (hole && Math.Abs(x - width / 2) < 10 && Math.Abs(y - height / 2) < 10) pixels[i] = pixels[i + 1] = pixels[i + 2] = pixels[i + 3] = 0;
                }
            }

            var bitmap = Platform.Images.FromPixels(width, height, 96, RasterFormat.Bgra32, pixels, width * 4);
            using var file = new FileStream(path, FileMode.Create);
            Platform.Images.Encode(bitmap, file, ImageEncoding.Png());
        }
    }
}
