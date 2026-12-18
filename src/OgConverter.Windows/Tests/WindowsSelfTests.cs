using System;
using System.IO;
using System.Threading.Tasks;
using System.Windows;
using OgConverter.Models;
using OgConverter.Services;
using OgConverter.Views;

namespace OgConverter.Tests
{
    /// <summary>What the portable self-test needs from Windows: Office test files, the HEIF encoder, the clipboard, Mark of the Web, WPF.</summary>
    public static class WindowsSelfTests
    {
        public static PlatformSelfTests Suites { get; } = new()
        {
            DragDrop = DragDropVerification.Run,
            WheelRequests = CheckWheelRequests,
            EditDialogs = CheckTrimTimes,
            CreateHeaderBackgroundDocx = OfficeFixtures.CreateHeaderBackgroundDocx,
            // LibreOffice can convert a deck, but only PowerPoint makes the test deck here
            CreatePresentation = DocumentEngine.HasPowerPoint ? OfficeFixtures.CreatePresentation : null,
            CountPresentationSlides = DocumentEngine.HasPowerPoint ? OfficeFixtures.CountPresentationSlides : null,
            WriteHeicAsync = TryWriteHeicAsync,
            ReadClipboardText = () =>
            {
                string text = "";
                RunSta(() => text = Clipboard.GetText());
                return text;
            },
            ReadClipboardImageAndFile = () =>
            {
                bool image = false, file = false;
                RunSta(() => { image = Clipboard.ContainsImage(); file = Clipboard.ContainsFileDropList(); });
                return (image, file);
            },
            // Mark of the Web, as a browser writes it
            MarkAsDownloaded = path => File.WriteAllText(path + ":Zone.Identifier", "[ZoneTransfer]\r\nZoneId=3\r\n")
        };

        private static void CheckTrimTimes()
        {
            foreach (var (text, expected) in new[] { ("65.5", 65.5), ("1:05", 65.0), ("1:02:03", 3723.0) })
            {
                if (!TrimDialog.TryParseTime(text, out double t) || Math.Abs(t - expected) > 0.001) throw new Exception($"Time '{text}' parsed as {t}");
            }
            if (TrimDialog.TryParseTime("abc", out _)) throw new Exception("Invalid time accepted");
        }

        /// <summary>
        /// What Send To, a shortcut and a drop on the exe hand over: <c>--wheel &lt;path&gt;...</c> with an optional
        /// mode, bare paths, folders, a missing path (the app turns that into exit code 2), and nothing at all.
        /// </summary>
        private static void CheckWheelRequests()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), "og-wheel-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(tempDir);
            try
            {
                string one = Path.Combine(tempDir, "one.png");
                string two = Path.Combine(tempDir, "two.png");
                string folder = Path.Combine(tempDir, "folder");
                File.WriteAllText(one, "x");
                File.WriteAllText(two, "x");
                Directory.CreateDirectory(folder);

                var single = WheelForwarder.ParseRequest(new[] { WheelForwarder.WheelArg, one });
                if (single is not { } s || s.Paths.Count != 1 || !SamePath(s.Paths[0], one) || s.Mode != WheelMode.Convert)
                    throw new Exception("--wheel with one file should open the convert wheel for that file");

                // Send To appends every selected file after the shortcut's argument
                var many = WheelForwarder.ParseRequest(new[] { WheelForwarder.WheelArg, one, two });
                if (many is not { } m || m.Paths.Count != 2 || !SamePath(m.Paths[0], one) || !SamePath(m.Paths[1], two))
                    throw new Exception("--wheel should accept every selected file, not just the first");

                // The mode may come before or after the paths
                foreach (var args in new[]
                {
                    new[] { WheelForwarder.WheelArg, WheelForwarder.ModeArg, "tools", one, two },
                    new[] { WheelForwarder.WheelArg, one, two, WheelForwarder.ModeArg, "tools" }
                })
                {
                    var tools = WheelForwarder.ParseRequest(args);
                    if (tools is not { } t || t.Paths.Count != 2 || t.Mode != WheelMode.Tools)
                        throw new Exception($"--mode tools not understood in: {string.Join(" ", args)}");
                }

                // Dropping files on the exe passes bare paths, without --wheel
                var bare = WheelForwarder.ParseRequest(new[] { one });
                if (bare is not { } b || b.Paths.Count != 1 || b.Mode != WheelMode.Convert)
                    throw new Exception("A bare file path should open the convert wheel");

                // Folders only have the Actions wheel; a mixed selection stays on Convert
                var onlyFolders = WheelForwarder.ParseRequest(new[] { WheelForwarder.WheelArg, folder });
                if (onlyFolders is not { } f || f.Mode != WheelMode.Actions)
                    throw new Exception("A folder should open the Actions wheel");
                var mixed = WheelForwarder.ParseRequest(new[] { WheelForwarder.WheelArg, one, folder });
                if (mixed is not { } x || x.Mode != WheelMode.Convert)
                    throw new Exception("A file and a folder together should keep the Convert wheel");

                // A missing path is kept for --wheel so the app can report it; bare paths must exist to count
                string missingPath = Path.Combine(tempDir, "gone.png");
                var missing = WheelForwarder.ParseRequest(new[] { WheelForwarder.WheelArg, missingPath });
                if (missing is not { } mm || mm.Paths.Count != 1 || !SamePath(mm.Paths[0], missingPath))
                    throw new Exception("--wheel should keep a missing path for the app to report");
                if (WheelForwarder.ParseRequest(new[] { missingPath }) != null)
                    throw new Exception("A bare missing path is not a wheel request");

                // The same file twice (Send To can append a duplicate) opens the wheel once
                var duplicate = WheelForwarder.ParseRequest(new[] { WheelForwarder.WheelArg, one, one });
                if (duplicate is not { } d || d.Paths.Count != 1)
                    throw new Exception("A repeated path should be listed once");

                // Nothing to show: no arguments, options only, or --wheel with nothing after it
                foreach (var args in new[] { Array.Empty<string>(), new[] { "--background" }, new[] { WheelForwarder.WheelArg } })
                {
                    if (WheelForwarder.ParseRequest(args) != null)
                        throw new Exception($"Not a wheel request: {string.Join(" ", args)}");
                }
            }
            finally
            {
                try { Directory.Delete(tempDir, true); } catch (IOException) { }
            }
        }

        private static bool SamePath(string left, string right) =>
            string.Equals(Path.GetFullPath(left), Path.GetFullPath(right), StringComparison.OrdinalIgnoreCase);

        /// <summary>HEIC through Windows' own encoder (HEIF + HEVC extensions); false when they aren't installed.</summary>
        private static async Task<bool> TryWriteHeicAsync(string path)
        {
            try
            {
                byte[] px = new byte[64 * 48 * 4];
                for (int i = 0; i < px.Length; i += 4) { px[i] = 40; px[i + 1] = 120; px[i + 2] = 220; px[i + 3] = 255; }
                File.WriteAllBytes(path, Array.Empty<byte>());
                var file = await global::Windows.Storage.StorageFile.GetFileFromPathAsync(path);
                using (var stream = await file.OpenAsync(global::Windows.Storage.FileAccessMode.ReadWrite))
                {
                    var encoder = await global::Windows.Graphics.Imaging.BitmapEncoder.CreateAsync(global::Windows.Graphics.Imaging.BitmapEncoder.HeifEncoderId, stream);
                    encoder.SetPixelData(global::Windows.Graphics.Imaging.BitmapPixelFormat.Bgra8, global::Windows.Graphics.Imaging.BitmapAlphaMode.Ignore, 64, 48, 96, 96, px);
                    await encoder.FlushAsync();
                }
                if (new FileInfo(path).Length > 0) return true;
                Console.WriteLine("     (HEIC encoder wrote nothing)");
                return false;
            }
            catch (Exception ex)
            {
                Console.WriteLine($"     (HEIC encoder: {ex.GetType().Name}: {ex.Message.Trim()})");
                return false;
            }
        }

        /// <summary>The clipboard needs an STA thread; the self-test runs on the thread pool.</summary>
        private static void RunSta(Action action)
        {
            Exception? error = null;
            var t = new System.Threading.Thread(() => { try { action(); } catch (Exception ex) { error = ex; } });
            t.SetApartmentState(System.Threading.ApartmentState.STA);
            t.Start();
            t.Join();
            if (error != null) throw error;
        }
    }
}
