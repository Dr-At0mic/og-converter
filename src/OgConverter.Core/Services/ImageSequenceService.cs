using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using OgConverter.Models;

namespace OgConverter.Services
{
    /// <summary>Exports a video's frames as numbered PNG or OpenEXR images in a folder.</summary>
    public static class ImageSequenceService
    {
        public const string ToolId = "tool_image_sequence";

        /// <summary>File extension (without the dot) for a sequence format.</summary>
        public static string ExtensionFor(ImageSequenceFormat format) =>
            format == ImageSequenceFormat.OpenExr ? "exr" : "png";

        /// <summary>Result label shown in Recent activity and the toast.</summary>
        public static string TargetFormat(ImageSequenceFormat format) =>
            format == ImageSequenceFormat.OpenExr ? "EXR sequence" : "PNG sequence";

        /// <summary>File name stem used for the frames and the default folder.</summary>
        public static string BaseName(string sourcePath)
        {
            string name = Path.GetFileNameWithoutExtension(sourcePath);
            return string.IsNullOrWhiteSpace(name) ? "frame" : name;
        }

        /// <summary>The folder used when the options don't name one: "&lt;name&gt;_png" or "&lt;name&gt;_exr" in the output directory.</summary>
        public static string DefaultFolder(string sourcePath, AppSettings settings, ImageSequenceFormat format) =>
            Path.Combine(ConversionEngine.GetOutputDirectory(sourcePath, settings), $"{BaseName(sourcePath)}_{ExtensionFor(format)}");

        /// <summary>
        /// Exports the selected frames into a folder and returns its path. Frames are numbered from 000001 in video order.
        /// Existing frames in the folder are replaced when overwrite is on; otherwise a numbered sibling folder is used.
        /// </summary>
        public static async Task<string> ExportAsync(string ffmpeg, string src, AppSettings settings, ImageSequenceOptions? options,
            IProgress<double>? progress)
        {
            if (options == null) throw new InvalidOperationException("No image sequence options were chosen.");
            Validate(options);

            var info = await MediaToolkit.ProbeAsync(ffmpeg, src);
            if (!info.HasVideo) throw new InvalidOperationException("No video stream was found in this file.");

            string ext = ExtensionFor(options.Format);
            string baseName = BaseName(src);
            string requestedFolder = string.IsNullOrWhiteSpace(options.OutputDirectory)
                ? DefaultFolder(src, settings, options.Format)
                : Path.TrimEndingDirectorySeparator(Path.GetFullPath(options.OutputDirectory.Trim()));

            if (settings.OverwriteExisting && File.Exists(requestedFolder))
                throw new InvalidOperationException($"The output path is a file: {requestedFolder}");

            string folder;
            lock (InUseFolders)
            {
                folder = settings.OverwriteExisting && !InUseFolders.Contains(FolderKey(requestedFolder, baseName, ext))
                    ? requestedFolder
                    : NextAvailableFolder(requestedFolder, baseName, ext);
                InUseFolders.Add(FolderKey(folder, baseName, ext));
            }

            bool createdFolder = !Directory.Exists(folder);
            // Frames are written to a temporary subfolder and moved up at the end, so a failed or cancelled export leaves
            // neither half a sequence nor a folder without its previous frames
            string partial = Path.Combine(folder, ".og-" + Guid.NewGuid().ToString("N"));
            try
            {
                Directory.CreateDirectory(partial);

                var args = new List<string>
                {
                    "-i", src,
                    "-map", "0:v:0", "-an", "-sn", "-dn",
                    "-vf", BuildFilters(options, info),
                    "-fps_mode", "passthrough",
                    "-start_number", "1"
                };
                if (options.Format == ImageSequenceFormat.OpenExr)
                {
                    args.AddRange(new[] { "-c:v", "exr", "-pix_fmt", "gbrpf32le" });
                }
                else
                {
                    args.AddRange(new[] { "-c:v", "png", "-pix_fmt", options.BitDepth == 16 ? "rgb48be" : "rgb24" });
                }
                // FFmpeg reads % in the output path as a pattern, so a % in a folder name is doubled
                args.Add(Path.Combine(partial.Replace("%", "%%"), $"%06d.{ext}"));

                await MediaToolkit.RunAsync(ffmpeg, args, SelectedDuration(options, info), progress);
                var frames = Directory.GetFiles(partial, "*." + ext);
                if (frames.Length == 0)
                {
                    int estimated = EstimateFrames(info);
                    string range = options.LastFrame > 0
                        ? $"frames {options.FirstFrame}-{options.LastFrame}"
                        : $"frames from {options.FirstFrame} on";
                    throw new InvalidOperationException(estimated > 0
                        ? $"No frames were extracted: the video has about {estimated} frames, so the chosen range ({range}) is past the end."
                        : $"No frames were extracted: the chosen range ({range}) is past the end of the video.");
                }

                if (settings.OverwriteExisting) DeleteFrames(folder, baseName, ext);
                foreach (string frame in frames)
                    File.Move(frame, Path.Combine(folder, $"{baseName}_{Path.GetFileName(frame)}"), settings.OverwriteExisting);
                return folder;
            }
            finally
            {
                // Best effort: a leftover temporary folder is harmless compared with the original error
                try { if (Directory.Exists(partial)) Directory.Delete(partial, recursive: true); } catch { }
                try { if (createdFolder && Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder); } catch { }
                lock (InUseFolders) InUseFolders.Remove(FolderKey(folder, baseName, ext));
            }
        }

        /// <summary>
        /// Folders an export is writing to now. Videos with the same name ("clip.mp4" and "clip.mov") in one batch would
        /// otherwise pick the same folder and mix their frames.
        /// </summary>
        private static readonly HashSet<string> InUseFolders = new(Platform.PathComparer);

        private static string FolderKey(string folder, string baseName, string ext) => Path.Combine(folder, $"{baseName}.{ext}");

        /// <summary>True when nothing would clash: no frames of this video there, and no running export writing them.</summary>
        private static bool IsFree(string folder, string baseName, string ext) =>
            !File.Exists(folder) && !InUseFolders.Contains(FolderKey(folder, baseName, ext)) && !HasAnyFrame(folder, baseName, ext);

        private static void Validate(ImageSequenceOptions o)
        {
            if (o.Format is not (ImageSequenceFormat.Png or ImageSequenceFormat.OpenExr))
                throw new InvalidOperationException("Choose PNG or OpenEXR for the image sequence.");
            if (o.Format == ImageSequenceFormat.Png && o.BitDepth is not (8 or 16))
                throw new InvalidOperationException("PNG frames are 8-bit or 16-bit; choose 8 or 16.");
            if (o.Format == ImageSequenceFormat.OpenExr && o.BitDepth != 32)
                throw new InvalidOperationException("OpenEXR frames are 32-bit float; choose a bit depth of 32.");
            if (o.FirstFrame < 1)
                throw new InvalidOperationException("The first frame must be 1 or more (frames are numbered from 1).");
            if (o.LastFrame < 0)
                throw new InvalidOperationException("The last frame must be 1 or more, or 0 for the end of the video.");
            if (o.LastFrame > 0 && o.LastFrame < o.FirstFrame)
                throw new InvalidOperationException("The last frame must be the same as the first frame or later.");
            if (o.Width < 0 || o.Height < 0)
                throw new InvalidOperationException("Width and height must be 0 (keep the source) or positive pixel counts.");
            if (double.IsNaN(o.FrameRate) || double.IsInfinity(o.FrameRate) || o.FrameRate < 0)
                throw new InvalidOperationException("Frame rate must be 0 (keep the source rate) or a positive number.");
        }

        /// <summary>FFmpeg filter chain: trim, reset timestamps, resample the rate if asked, and scale if asked.</summary>
        private static string BuildFilters(ImageSequenceOptions o, MediaInfo info)
        {
            var filters = new List<string>();
            string trim = $"trim=start_frame={o.FirstFrame - 1}";
            if (o.LastFrame > 0) trim += $":end_frame={o.LastFrame}";
            filters.Add(trim);
            filters.Add("setpts=PTS-STARTPTS");

            if (o.FrameRate > 0 && (info.Fps <= 0 || Math.Abs(o.FrameRate - info.Fps) > 0.001))
                filters.Add($"fps={Number(o.FrameRate)}");

            // Leaving a side at 0 keeps it at the source size or follows the other side's aspect ratio; no scaler when both stay at the source
            bool widthIsSource = o.Width == 0 || (info.Width > 0 && o.Width == info.Width);
            bool heightIsSource = o.Height == 0 || (info.Height > 0 && o.Height == info.Height);
            if (!(widthIsSource && heightIsSource))
            {
                string width = o.Width == 0 ? "-1" : o.Width.ToString(CultureInfo.InvariantCulture);
                string height = o.Height == 0 ? "-1" : o.Height.ToString(CultureInfo.InvariantCulture);
                filters.Add($"scale={width}:{height}:flags=lanczos");
            }
            return string.Join(",", filters);
        }

        private static string Number(double value) => value.ToString("0.######", CultureInfo.InvariantCulture);

        private static int EstimateFrames(MediaInfo info) =>
            info.Fps > 0 && info.DurationSeconds > 0 ? Math.Max(1, (int)Math.Floor(info.DurationSeconds * info.Fps + 0.5)) : 0;

        /// <summary>Seconds covered by the exported range, so the progress bar reaches 100% at the last chosen frame.</summary>
        private static double SelectedDuration(ImageSequenceOptions o, MediaInfo info)
        {
            if (info.DurationSeconds <= 0 || info.Fps <= 0) return 0;
            int estimated = EstimateFrames(info);
            int count;
            if (o.LastFrame > 0) count = o.LastFrame - o.FirstFrame + 1;
            else count = estimated > 0 ? Math.Max(0, estimated - o.FirstFrame + 1) : 0;
            if (count <= 0) return 0;
            return Math.Min(count / info.Fps, info.DurationSeconds);
        }

        /// <summary>The requested folder if it is free (or only holds unrelated files), else "name_1", "name_2"…</summary>
        private static string NextAvailableFolder(string folder, string baseName, string ext)
        {
            if (IsFree(folder, baseName, ext)) return folder;

            string trimmed = Path.TrimEndingDirectorySeparator(folder);
            string? parent = Path.GetDirectoryName(trimmed);
            string name = Path.GetFileName(trimmed);
            if (string.IsNullOrEmpty(parent) || string.IsNullOrEmpty(name))
                throw new InvalidOperationException("The output folder already has frames from this video. Choose another folder or turn on overwrite in Settings.");

            for (int i = 1; ; i++)
            {
                string candidate = Path.Combine(parent, $"{name}_{i}");
                if (IsFree(candidate, baseName, ext)) return candidate;
            }
        }

        private static string FramePattern(string baseName, string ext) =>
            $"^{Regex.Escape(baseName)}_\\d{{6,}}\\.{Regex.Escape(ext)}$";

        private static bool HasAnyFrame(string folder, string baseName, string ext)
        {
            if (!Directory.Exists(folder)) return false;
            string pattern = FramePattern(baseName, ext);
            try
            {
                return Directory.EnumerateFiles(folder).Any(file =>
                    Regex.IsMatch(Path.GetFileName(file), pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant));
            }
            catch
            {
                return false;
            }
        }

        /// <summary>Deletes only this video's numbered frames, leaving any other files in the folder untouched.</summary>
        private static void DeleteFrames(string folder, string baseName, string ext)
        {
            if (!Directory.Exists(folder)) return;
            string pattern = FramePattern(baseName, ext);
            try
            {
                foreach (string file in Directory.EnumerateFiles(folder).ToList())
                {
                    if (!Regex.IsMatch(Path.GetFileName(file), pattern, RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) continue;
                    try { File.Delete(file); } catch { }
                }
            }
            catch
            {
                // Best-effort cleanup after a failure or cancellation
            }
        }
    }
}
