using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using OgConverter.Models;
using OgConverter.Services;

namespace OgConverter.Tests
{
    /// <summary>Crop (images, animated GIF, video), Trim (precise and fast) and SHA-256 results.</summary>
    public static class EditVerification
    {
        public static async Task RunAsync(ConversionEngine engine, AppSettings settings, string tempDir, string testPng, PlatformSelfTests platform)
        {
            Console.WriteLine("[20] Crop / Trim");

            // SHA-256 reports the hash instead of a fake size comparison
            var sha = await engine.ExecuteAsync(testPng, new WheelItem { Id = "tool_sha256", Title = "SHA-256", Mode = WheelMode.Tools }, settings);
            Console.WriteLine($"     SHA-256: Success={sha.IsSuccess} Detail='{sha.DetailText}'");
            if (!sha.IsSuccess || sha.ResultText?.Length != 64 || sha.SizeComparisonText != "") throw new Exception("SHA-256 result missing");

            // Images: every format that has a dedicated save path, plus WebP through FFmpeg
            foreach (string ext in new[] { "png", "jpg", "bmp", "tiff", "webp" })
            {
                string src = testPng;
                if (ext != "png")
                {
                    var conv = await engine.ExecuteAsync(testPng, new WheelItem { Id = $"conv_{ext}", Title = ext.ToUpperInvariant(), Extension = ext, Mode = WheelMode.Convert }, settings);
                    if (!conv.IsSuccess) { Console.WriteLine($"     (skip {ext}: {conv.ErrorMessage})"); continue; }
                    src = conv.TargetPath;
                }
                var job = await Crop(engine, settings, src, new PixelRect(10, 20, 50, 40));
                var size = ImageSize(job.TargetPath);
                Console.WriteLine($"     Crop {ext,-5} Success={job.IsSuccess} {Path.GetFileName(job.TargetPath)} {size.Width}x{size.Height} {job.ErrorMessage}");
                if (!job.IsSuccess || size != (50, 40) || !job.TargetPath.EndsWith("." + ext, StringComparison.OrdinalIgnoreCase))
                    throw new Exception($"Crop {ext} failed");
            }

            // Image Sequence shows up in the video Tools wheel even without FFmpeg, but only where its dialog exists (Windows)
            var seqTools = FormatRegistry.GetWheelItems(Path.Combine(tempDir, "wheel-clip.mp4"), WheelMode.Tools);
            if (seqTools.Any(i => i.Id == ImageSequenceService.ToolId) != OperatingSystem.IsWindows())
                throw new Exception("Image Sequence should be in the video Tools wheel on Windows only");

            if (engine.FFmpegPath == null)
            {
                Console.WriteLine("     (FFmpeg missing: skipping GIF and video checks)");
                return;
            }

            // Animated GIF keeps its frames
            string gif = Path.Combine(tempDir, "anim.gif");
            await MediaToolkit.RunAsync(engine.FFmpegPath, new[] { "-f", "lavfi", "-i", "testsrc=size=160x120:rate=5:duration=1", gif });
            var gifJob = await Crop(engine, settings, gif, new PixelRect(20, 10, 80, 60));
            var gifInfo = await MediaToolkit.ProbeAsync(engine.FFmpegPath, gifJob.TargetPath);
            int frames = await CountFramesAsync(gifJob.TargetPath);
            Console.WriteLine($"     Crop gif   Success={gifJob.IsSuccess} {gifInfo.Width}x{gifInfo.Height}, {frames} frames {gifJob.ErrorMessage}");
            if (!gifJob.IsSuccess || gifInfo.Width != 80 || gifInfo.Height != 60 || frames < 2) throw new Exception("Animated GIF crop failed");

            // Video with sound, 6 s
            string video = Path.Combine(tempDir, "clip.mp4");
            await MediaToolkit.RunAsync(engine.FFmpegPath, new[] { "-f", "lavfi", "-i", "testsrc=size=320x240:rate=25:duration=6",
                "-f", "lavfi", "-i", "sine=frequency=440:duration=6", "-c:v", "libx264", "-pix_fmt", "yuv420p", "-c:a", "aac", "-shortest", video });

            // Odd sizes are rounded down to even for 4:2:0
            var cropJob = await Crop(engine, settings, video, new PixelRect(11, 21, 101, 81));
            var cropInfo = await MediaToolkit.ProbeAsync(engine.FFmpegPath, cropJob.TargetPath);
            Console.WriteLine($"     Crop mp4   Success={cropJob.IsSuccess} {cropInfo.Width}x{cropInfo.Height} audio={cropInfo.HasAudio} {cropJob.ErrorMessage}");
            if (!cropJob.IsSuccess || cropInfo.Width != 100 || cropInfo.Height != 80 || !cropInfo.HasAudio) throw new Exception("Video crop failed");

            foreach (bool fast in new[] { false, true })
            {
                var p = new ToolParameters { TrimStart = 1.5, TrimEnd = 4, TrimFast = fast };
                var trim = await engine.ExecuteAsync(video, new WheelItem { Id = "tool_trim", Title = "Trim", Mode = WheelMode.Tools }, settings, p);
                var info = trim.IsSuccess ? await MediaToolkit.ProbeAsync(engine.FFmpegPath, trim.TargetPath) : new MediaInfo();
                Console.WriteLine($"     Trim {(fast ? "fast" : "exact"),-5} Success={trim.IsSuccess} {Path.GetFileName(trim.TargetPath)} {info.DurationSeconds:0.00}s audio={info.HasAudio} {trim.ErrorMessage}");
                // Stream copy snaps to a keyframe, so only the exact cut has a tight tolerance
                double tolerance = fast ? 2.0 : 0.15;
                if (!trim.IsSuccess || Math.Abs(info.DurationSeconds - 2.5) > tolerance || !info.HasAudio) throw new Exception($"Trim (fast={fast}) failed");
            }

            var bad = await engine.ExecuteAsync(video, new WheelItem { Id = "tool_trim", Title = "Trim", Mode = WheelMode.Tools }, settings,
                new ToolParameters { TrimStart = 3, TrimEnd = 3 });
            if (bad.IsSuccess) throw new Exception("An empty trim should be rejected");

            // Image Sequence: numbered PNG / OpenEXR frames from MP4 and MOV, with range, size, rate and folder choices
            string seqMp4 = Path.Combine(tempDir, "seq_source.mp4");
            await MediaToolkit.RunAsync(engine.FFmpegPath, new[] { "-f", "lavfi", "-i", "color=c=black:s=64x48:r=10:d=1",
                "-vf", "geq=lum='20+N*20':cb=128:cr=128", "-c:v", "libx264", "-crf", "0", "-pix_fmt", "yuv420p", seqMp4 });
            string seqMov = Path.Combine(tempDir, "seq_source.mov");
            await MediaToolkit.RunAsync(engine.FFmpegPath, new[] { "-i", seqMp4, "-c", "copy", seqMov });

            var seqSettings = new AppSettings { SaveInSameDirectory = true, OverwriteExisting = false };
            var seqItem = new WheelItem { Id = ImageSequenceService.ToolId, Title = "Image Sequence", Mode = WheelMode.Tools };

            // Full PNG, 8-bit, source size: 10 frames numbered from 1, pixel-identical to the source frames
            double seqProgress = 0;
            var fullSeq = await engine.ExecuteAsync(seqMp4, seqItem, seqSettings,
                new ToolParameters { ImageSequence = new ImageSequenceOptions { Format = ImageSequenceFormat.Png, BitDepth = 8 } },
                new SyncProgress(f => seqProgress = f));
            string pngFolder = Path.Combine(tempDir, "seq_source_png");
            var pngFiles = Directory.Exists(fullSeq.TargetPath) ? Directory.GetFiles(fullSeq.TargetPath, "*.png").OrderBy(f => f, StringComparer.Ordinal).ToArray() : Array.Empty<string>();
            Console.WriteLine($"     Image Sequence PNG  Success={fullSeq.IsSuccess} {pngFiles.Length} frames progress={seqProgress:0.00} {fullSeq.ErrorMessage}");
            if (!fullSeq.IsSuccess || fullSeq.TargetFormat != "PNG sequence" || fullSeq.TargetPath != pngFolder || pngFiles.Length != 10 || seqProgress <= 0.5)
                throw new Exception("Full PNG 8-bit image sequence failed");
            for (int i = 0; i < pngFiles.Length; i++)
                if (Path.GetFileName(pngFiles[i]) != $"seq_source_{i + 1:D6}.png") throw new Exception("Unexpected PNG sequence file name");
            var pngHead = ReadPngHeader(pngFiles[0]);
            if (pngHead != (64, 48, 8, 2)) throw new Exception($"Unexpected PNG header: {pngHead}");
            await AssertPngMatchesFrameAsync(engine.FFmpegPath, seqMp4, 1, pngFiles[0], "seq_ref_mp4_1", tempDir);
            await AssertPngMatchesFrameAsync(engine.FFmpegPath, seqMp4, 10, pngFiles[9], "seq_ref_mp4_10", tempDir);

            // MOV, frames 3–7 scaled to 32×24 as 16-bit PNG: 5 frames, values match the selected source frames scaled
            string rangeFolder = Path.Combine(tempDir, "seq_range");
            double rangeProgress = 0;
            var rangeSeq = await engine.ExecuteAsync(seqMov, seqItem, seqSettings,
                new ToolParameters { ImageSequence = new ImageSequenceOptions { Format = ImageSequenceFormat.Png, BitDepth = 16, FirstFrame = 3, LastFrame = 7, Width = 32, Height = 24, OutputDirectory = rangeFolder } },
                new SyncProgress(f => rangeProgress = f));
            var rangeFiles = Directory.Exists(rangeSeq.TargetPath) ? Directory.GetFiles(rangeSeq.TargetPath, "*.png").OrderBy(f => f, StringComparer.Ordinal).ToArray() : Array.Empty<string>();
            Console.WriteLine($"     Image Sequence MOV  Success={rangeSeq.IsSuccess} {rangeFiles.Length} frames progress={rangeProgress:0.00} {rangeSeq.ErrorMessage}");
            if (!rangeSeq.IsSuccess || rangeFiles.Length != 5 || rangeSeq.TargetPath != rangeFolder || rangeProgress <= 0.5)
                throw new Exception("MOV range 16-bit image sequence failed");
            for (int i = 0; i < rangeFiles.Length; i++)
                if (Path.GetFileName(rangeFiles[i]) != $"seq_source_{i + 1:D6}.png") throw new Exception("Unexpected ranged PNG file name");
            var rangeHead = ReadPngHeader(rangeFiles[0]);
            if (rangeHead != (32, 24, 16, 2)) throw new Exception($"Unexpected 16-bit PNG header: {rangeHead}");
            await AssertPng16MatchesFrameAsync(engine.FFmpegPath, seqMov, 3, 32, 24, rangeFiles[0], "seq_ref_16_3", tempDir);
            await AssertPng16MatchesFrameAsync(engine.FFmpegPath, seqMov, 7, 32, 24, rangeFiles[4], "seq_ref_16_7", tempDir);

            // OpenEXR: 32-bit float, 3 frames, half-float RGBA/BGR channel order written as R, G and B
            string exrFolder = Path.Combine(tempDir, "seq_exr");
            var exrSeq = await engine.ExecuteAsync(seqMp4, seqItem, seqSettings,
                new ToolParameters { ImageSequence = new ImageSequenceOptions { Format = ImageSequenceFormat.OpenExr, BitDepth = 32, FirstFrame = 1, LastFrame = 3, OutputDirectory = exrFolder } });
            var exrFiles = Directory.Exists(exrSeq.TargetPath) ? Directory.GetFiles(exrSeq.TargetPath, "*.exr").OrderBy(f => f, StringComparer.Ordinal).ToArray() : Array.Empty<string>();
            Console.WriteLine($"     Image Sequence EXR  Success={exrSeq.IsSuccess} {exrFiles.Length} frames {exrSeq.ErrorMessage}");
            if (!exrSeq.IsSuccess || exrSeq.TargetFormat != "EXR sequence" || exrFiles.Length != 3)
                throw new Exception("OpenEXR image sequence failed");
            for (int i = 0; i < exrFiles.Length; i++)
                if (Path.GetFileName(exrFiles[i]) != $"seq_source_{i + 1:D6}.exr") throw new Exception("Unexpected EXR file name");
            var exrBytes = File.ReadAllBytes(exrFiles[0]);
            if (exrBytes.Length < 100 || exrBytes[0] != 0x76 || exrBytes[1] != 0x2F || exrBytes[2] != 0x31 || exrBytes[3] != 0x01)
                throw new Exception("EXR magic number missing");
            var exrChannels = ReadExrChannels(exrBytes);
            if (!exrChannels.Contains("R") || !exrChannels.Contains("G") || !exrChannels.Contains("B"))
                throw new Exception($"EXR channels missing: {string.Join(",", exrChannels)}");

            // Frame rate 10 → 5 fps halves the number of frames
            string fpsFolder = Path.Combine(tempDir, "seq_fps");
            var fpsSeq = await engine.ExecuteAsync(seqMp4, seqItem, seqSettings,
                new ToolParameters { ImageSequence = new ImageSequenceOptions { Format = ImageSequenceFormat.Png, BitDepth = 8, FrameRate = 5, OutputDirectory = fpsFolder } });
            var fpsFiles = Directory.Exists(fpsSeq.TargetPath) ? Directory.GetFiles(fpsSeq.TargetPath, "*.png") : Array.Empty<string>();
            Console.WriteLine($"     Image Sequence fps  Success={fpsSeq.IsSuccess} {fpsFiles.Length} frames {fpsSeq.ErrorMessage}");
            if (!fpsSeq.IsSuccess || fpsFiles.Length != 5) throw new Exception("Frame rate image sequence failed");

            // Default folder: a second run uses a numbered sibling; an existing folder with unrelated files is reused
            var sibling = await engine.ExecuteAsync(seqMp4, seqItem, seqSettings,
                new ToolParameters { ImageSequence = new ImageSequenceOptions { Format = ImageSequenceFormat.Png, BitDepth = 8, FirstFrame = 1, LastFrame = 1 } });
            if (!sibling.IsSuccess || sibling.TargetPath != pngFolder + "_1" || Directory.GetFiles(sibling.TargetPath, "*.png").Length != 1)
                throw new Exception($"Default folder sibling failed: {sibling.TargetPath} {sibling.ErrorMessage}");

            string reusable = pngFolder + "_2";
            Directory.CreateDirectory(reusable);
            File.WriteAllText(Path.Combine(reusable, "notes.txt"), "keep");
            var reused = await engine.ExecuteAsync(seqMp4, seqItem, seqSettings,
                new ToolParameters { ImageSequence = new ImageSequenceOptions { Format = ImageSequenceFormat.Png, BitDepth = 8, FirstFrame = 1, LastFrame = 1 } });
            if (!reused.IsSuccess || reused.TargetPath != reusable || !File.Exists(Path.Combine(reusable, "notes.txt")) || Directory.GetFiles(reusable, "*.png").Length != 1)
                throw new Exception($"Reusing a folder with unrelated files failed: {reused.TargetPath} {reused.ErrorMessage}");

            // Overwrite on: replaces stale frames of this video in the requested folder, keeping unrelated files
            string staleFolder = Path.Combine(tempDir, "seq_stale");
            Directory.CreateDirectory(staleFolder);
            File.WriteAllText(Path.Combine(staleFolder, "seq_source_000099.png"), "stale");
            File.WriteAllText(Path.Combine(staleFolder, "notes.txt"), "keep");
            var overwriteSettings = new AppSettings { OverwriteExisting = true };
            var overwritten = await engine.ExecuteAsync(seqMp4, seqItem, overwriteSettings,
                new ToolParameters { ImageSequence = new ImageSequenceOptions { Format = ImageSequenceFormat.Png, BitDepth = 8, OutputDirectory = staleFolder } });
            var stalePngs = Directory.GetFiles(staleFolder, "*.png").OrderBy(f => f, StringComparer.Ordinal).ToArray();
            Console.WriteLine($"     Image Sequence overwrite Success={overwritten.IsSuccess} {stalePngs.Length} PNGs notes={File.Exists(Path.Combine(staleFolder, "notes.txt"))}");
            if (!overwritten.IsSuccess || stalePngs.Length != 10 || File.Exists(Path.Combine(staleFolder, "seq_source_000099.png"))
                || !File.Exists(Path.Combine(staleFolder, "notes.txt")) || Path.GetFileName(stalePngs[0]) != "seq_source_000001.png")
                throw new Exception("Overwrite image sequence failed");

            // A failed export keeps the frames that were there, also with overwrite on
            var failedOverwrite = await engine.ExecuteAsync(seqMp4, seqItem, overwriteSettings,
                new ToolParameters { ImageSequence = new ImageSequenceOptions { Format = ImageSequenceFormat.Png, BitDepth = 8, FirstFrame = 50, OutputDirectory = staleFolder } });
            if (failedOverwrite.IsSuccess || Directory.GetFiles(staleFolder, "*.png").Length != 10 || Directory.GetDirectories(staleFolder).Length != 0)
                throw new Exception("A failed overwrite should keep the previous frames");

            // % in the file and folder name isn't an FFmpeg pattern
            string percentMp4 = Path.Combine(tempDir, "50% off %03d.mp4");
            File.Copy(seqMp4, percentMp4);
            string percentFolder = Path.Combine(tempDir, "100% %d frames");
            var percent = await engine.ExecuteAsync(percentMp4, seqItem, seqSettings,
                new ToolParameters { ImageSequence = new ImageSequenceOptions { Format = ImageSequenceFormat.Png, BitDepth = 8, OutputDirectory = percentFolder } });
            Console.WriteLine($"     Image Sequence %    Success={percent.IsSuccess} {percent.ErrorMessage}");
            if (!percent.IsSuccess || Directory.GetFiles(percentFolder).Length != 10 || !File.Exists(Path.Combine(percentFolder, "50% off %03d_000010.png")))
                throw new Exception("Image sequence with % in its names failed");

            // Two videos with the same name exported at once, with overwrite off and on, each get their own folder
            foreach (bool overwrite in new[] { false, true })
            {
                string sameFolder = Path.Combine(tempDir, "seq_same_" + overwrite);
                var both = await Task.WhenAll(new[] { seqMp4, seqMov }.Select(video => engine.ExecuteAsync(video, seqItem, new AppSettings { OverwriteExisting = overwrite },
                    new ToolParameters { ImageSequence = new ImageSequenceOptions { Format = ImageSequenceFormat.Png, BitDepth = 8, OutputDirectory = sameFolder } })));
                if (both.Any(j => !j.IsSuccess || Directory.GetFiles(j.TargetPath).Length != 10) || both[0].TargetPath == both[1].TargetPath)
                    throw new Exception("Same-named videos should be exported to separate folders");
            }

            // Invalid options are rejected before FFmpeg runs
            var invalidSeqOptions = new[]
            {
                new ImageSequenceOptions { Format = ImageSequenceFormat.Png, BitDepth = 8, FirstFrame = 0 },
                new ImageSequenceOptions { Format = ImageSequenceFormat.Png, BitDepth = 8, FirstFrame = 5, LastFrame = 2 },
                new ImageSequenceOptions { Format = ImageSequenceFormat.Png, BitDepth = 32 },
                new ImageSequenceOptions { Format = ImageSequenceFormat.OpenExr, BitDepth = 16 },
                new ImageSequenceOptions { Format = ImageSequenceFormat.Png, BitDepth = 8, FrameRate = -1 }
            };
            foreach (var invalidOptions in invalidSeqOptions)
            {
                var rejected = await engine.ExecuteAsync(seqMp4, seqItem, seqSettings, new ToolParameters { ImageSequence = invalidOptions });
                if (rejected.IsSuccess) throw new Exception("An invalid image sequence option should be rejected");
            }

            // A range past the end fails with a clear message and leaves no folder behind
            string pastFolder = Path.Combine(tempDir, "seq_past");
            var past = await engine.ExecuteAsync(seqMp4, seqItem, seqSettings,
                new ToolParameters { ImageSequence = new ImageSequenceOptions { Format = ImageSequenceFormat.Png, BitDepth = 8, FirstFrame = 50, LastFrame = 60, OutputDirectory = pastFolder } });
            Console.WriteLine($"     Image Sequence past Success={past.IsSuccess} '{past.ErrorMessage}'");
            if (past.IsSuccess || past.ErrorMessage == null || !past.ErrorMessage.Contains("No frames were extracted") || !past.ErrorMessage.Contains("10 frames")
                || Directory.Exists(pastFolder))
                throw new Exception("Range past the end should fail without leaving files");

            platform.EditDialogs?.Invoke();
        }

        private static (int Width, int Height, int BitDepth, int ColorType) ReadPngHeader(string path)
        {
            byte[] head = new byte[26];
            using (var fs = File.OpenRead(path)) fs.ReadExactly(head);
            int width = (head[16] << 24) | (head[17] << 16) | (head[18] << 8) | head[19];
            int height = (head[20] << 24) | (head[21] << 16) | (head[22] << 8) | head[23];
            return (width, height, head[24], head[25]);
        }

        private static byte[] Bgra(string path)
        {
            var img = ImageCodec.TryLoad(path, applyOrientation: false, maxDimension: 0)
                ?? throw new Exception($"Could not decode {Path.GetFileName(path)}");
            return Platform.Images.ToBgra(img.Bitmap).Pixels;
        }

        private static async Task AssertPngMatchesFrameAsync(string ffmpeg, string src, int frame, string actualPng, string prefix, string tempDir)
        {
            string reference = Path.Combine(tempDir, prefix + "_ref.png");
            await MediaToolkit.RunAsync(ffmpeg, new[] { "-i", src, "-map", "0:v:0", "-vf", $"select=eq(n\\,{frame - 1})",
                "-frames:v", "1", "-update", "1", reference });
            if (!Bgra(actualPng).SequenceEqual(Bgra(reference)))
                throw new Exception($"{Path.GetFileName(actualPng)} pixels differ from source frame {frame}");
        }

        private static async Task AssertPng16MatchesFrameAsync(string ffmpeg, string src, int frame, int width, int height, string actualPng, string prefix, string tempDir)
        {
            string reference = Path.Combine(tempDir, prefix + "_ref.png");
            await MediaToolkit.RunAsync(ffmpeg, new[] { "-i", src, "-map", "0:v:0",
                "-vf", $"select=eq(n\\,{frame - 1}),scale={width}:{height}:flags=lanczos",
                "-frames:v", "1", "-update", "1", "-c:v", "png", "-pix_fmt", "rgb48be", reference });
            byte[] actual = await DecodeRaw16Async(ffmpeg, actualPng, Path.Combine(tempDir, prefix + "_actual.raw"));
            byte[] expected = await DecodeRaw16Async(ffmpeg, reference, Path.Combine(tempDir, prefix + "_expected.raw"));
            if (!actual.SequenceEqual(expected))
                throw new Exception($"{Path.GetFileName(actualPng)} 16-bit pixels differ from source frame {frame}");
        }

        private static async Task<byte[]> DecodeRaw16Async(string ffmpeg, string png, string raw)
        {
            await MediaToolkit.RunAsync(ffmpeg, new[] { "-i", png, "-f", "rawvideo", "-pix_fmt", "rgb48le", raw });
            return File.ReadAllBytes(raw);
        }

        private static List<string> ReadExrChannels(byte[] bytes)
        {
            byte[] marker = Encoding.ASCII.GetBytes("channels\0chlist\0");
            int pos = -1;
            for (int i = 0; i <= 256 && i + marker.Length <= bytes.Length; i++)
            {
                bool match = true;
                for (int j = 0; j < marker.Length; j++)
                {
                    if (bytes[i + j] != marker[j]) { match = false; break; }
                }
                if (match) { pos = i + marker.Length; break; }
            }
            if (pos < 0) throw new Exception("EXR header has no channel list");
            pos += 4; // attribute size
            var names = new List<string>();
            while (pos < bytes.Length)
            {
                int start = pos;
                while (pos < bytes.Length && bytes[pos] != 0) pos++;
                if (pos == start) break;
                names.Add(Encoding.ASCII.GetString(bytes, start, pos - start));
                pos += 1 + 16; // NUL, then pixel type, pLinear, reserved, x/y sampling
            }
            return names;
        }

        private static Task<ConversionJob> Crop(ConversionEngine engine, AppSettings settings, string src, PixelRect rect) =>
            engine.ExecuteAsync(src, new WheelItem { Id = "tool_crop", Title = "Crop", Mode = WheelMode.Tools }, settings, new ToolParameters { Crop = rect });

        private static (int Width, int Height) ImageSize(string path)
        {
            var img = ImageCodec.TryLoad(path, applyOrientation: false, maxDimension: 0);
            return img == null ? (0, 0) : (img.Bitmap.Width, img.Bitmap.Height);
        }

        private static Task<int> CountFramesAsync(string gif) => Task.Run(() => Platform.Images.CountGifFrames(gif));
    }
}
