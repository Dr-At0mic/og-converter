using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Pipes;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Threading;
using OgConverter.Models;

namespace OgConverter.Services
{
    /// <summary>
    /// The Windows side of "one app per user": a launch that asks for the wheel (Send To, a shortcut,
    /// <c>og-converter.exe --wheel &lt;file&gt;</c>, or files dropped on the exe) hands the paths to the running
    /// instance over a named pipe and exits, instead of killing it and starting over.
    /// </summary>
    public static class WheelForwarder
    {
        /// <summary>Opens the wheel for the paths that follow: <c>--wheel &lt;path&gt;... [--mode convert|tools|actions]</c>.</summary>
        public const string WheelArg = "--wheel";
        /// <summary>Which wheel <see cref="WheelArg"/> opens; convert when absent.</summary>
        public const string ModeArg = "--mode";

        private const int ConnectAttempts = 6;
        private const int ConnectTimeoutMs = 400;
        private const int RetryDelayMs = 150;

        /// <summary>One pipe per exe and user, so a Store copy and a portable copy never answer for each other.</summary>
        private static readonly string PipeName = BuildPipeName();

        private static string BuildPipeName()
        {
            string exe = Environment.ProcessPath ?? "og-converter";
            byte[] hash = SHA256.HashData(Encoding.UTF8.GetBytes(exe.ToLowerInvariant()));
            return "OGConverter.Wheel." + Convert.ToHexString(hash, 0, 8);
        }

        /// <summary>
        /// The wheel this launch asks for: <c>--wheel &lt;path&gt;... [--mode ...]</c>, or existing file and folder
        /// paths on their own (what Send To and dropping files on the exe pass). Null when this isn't a wheel request.
        /// </summary>
        public static (IReadOnlyList<string> Paths, WheelMode Mode)? ParseRequest(string[] args)
        {
            var raw = new List<string>();
            bool wheel = Array.IndexOf(args, WheelArg) >= 0;

            if (wheel)
            {
                // Everything after --wheel that isn't an option is a selected path; Send To appends them all
                for (int i = Array.IndexOf(args, WheelArg) + 1; i < args.Length; i++)
                {
                    if (args[i] == ModeArg) { i++; continue; }
                    if (args[i].StartsWith("--", StringComparison.Ordinal)) continue;
                    raw.Add(args[i]);
                }
            }
            else
            {
                // A bare path: options such as --background start with "--", so they can't be mistaken for one
                foreach (string arg in args)
                {
                    if (!arg.StartsWith("--", StringComparison.Ordinal) && (File.Exists(arg) || Directory.Exists(arg))) raw.Add(arg);
                }
            }
            if (raw.Count == 0) return null;

            WheelMode mode;
            int m = Array.IndexOf(args, ModeArg);
            if (wheel && m >= 0 && m + 1 < args.Length) mode = ParseMode(args[m + 1]);
            else mode = WheelMode.Convert;

            var paths = new List<string>(raw.Count);
            foreach (string item in raw)
            {
                string path;
                try
                {
                    path = DroppedPaths.ToLocalPath(item) ?? Path.GetFullPath(item);
                }
                catch (Exception ex) when (ex is ArgumentException or NotSupportedException or PathTooLongException)
                {
                    path = item;
                }
                if (!paths.Exists(p => string.Equals(p, path, StringComparison.OrdinalIgnoreCase))) paths.Add(path);
            }

            // A selection of folders only has the Actions wheel
            if (mode == WheelMode.Convert && paths.TrueForAll(Directory.Exists)) mode = WheelMode.Actions;
            return (paths, mode);
        }

        public static WheelMode ParseMode(string? mode) => mode?.Trim().ToLowerInvariant() switch
        {
            "tools" or "tool" => WheelMode.Tools,
            "actions" or "action" => WheelMode.Actions,
            _ => WheelMode.Convert
        };

        /// <summary>Hands the request to the running instance. False when no instance answered (start one instead).</summary>
        public static bool TrySend(IReadOnlyList<string> paths, WheelMode mode)
        {
            // Waiting for an answer takes seconds, so only do it when there's a copy that could give one
            if (paths.Count == 0 || !IsAnotherCopyRunning()) return false;
            for (int attempt = 0; attempt < ConnectAttempts; attempt++)
            {
                try
                {
                    using var client = new NamedPipeClientStream(".", PipeName, PipeDirection.Out, PipeOptions.CurrentUserOnly);
                    client.Connect(ConnectTimeoutMs);
                    using var writer = new StreamWriter(client, new UTF8Encoding(false)) { AutoFlush = true };
                    writer.WriteLine(mode.ToString());
                    writer.WriteLine(paths.Count);
                    foreach (string path in paths) writer.WriteLine(path);
                    return true;
                }
                catch (Exception ex) when (ex is TimeoutException or IOException or UnauthorizedAccessException) { }

                Thread.Sleep(RetryDelayMs);
            }
            return false;
        }

        /// <summary>Whether another process of this same exe is running (it may still be starting, with no pipe yet).</summary>
        private static bool IsAnotherCopyRunning()
        {
            using var current = Process.GetCurrentProcess();
            foreach (var process in Process.GetProcessesByName(current.ProcessName))
            {
                using (process)
                {
                    if (process.Id == current.Id) continue;
                    try
                    {
                        if (string.Equals(process.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase)) return true;
                    }
                    catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or InvalidOperationException) { } // elevated, or just exited
                }
            }
            return false;
        }

        /// <summary>
        /// Listens for wheel requests from later launches until the process exits. <paramref name="show"/> runs on
        /// the UI thread, like a request from the keyboard hook.
        /// </summary>
        public static void StartServer(Dispatcher dispatcher, Action<IReadOnlyList<string>, WheelMode> show)
        {
            var thread = new Thread(() =>
            {
                while (true)
                {
                    try
                    {
                        using var server = new NamedPipeServerStream(PipeName, PipeDirection.In, 1,
                            PipeTransmissionMode.Byte, PipeOptions.CurrentUserOnly);
                        server.WaitForConnection();
                        using var reader = new StreamReader(server, Encoding.UTF8);
                        string modeText = reader.ReadLine() ?? "";
                        int.TryParse(reader.ReadLine(), out int count);
                        if (count <= 0) continue;

                        var paths = new List<string>(count);
                        for (int i = 0; i < count; i++)
                        {
                            string? path = reader.ReadLine();
                            if (!string.IsNullOrWhiteSpace(path)) paths.Add(path);
                        }
                        if (paths.Count == 0) continue;

                        WheelMode mode = ParseMode(modeText);
                        dispatcher.BeginInvoke(() =>
                        {
                            try { show(paths, mode); }
                            catch (Exception ex) { Debug.WriteLine($"[OG Converter] Wheel request failed: {ex}"); }
                        });
                    }
                    catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ObjectDisposedException) { }
                    catch (Exception ex)
                    {
                        // Never let an unexpected error take the app down with the listener
                        Debug.WriteLine($"[OG Converter] Wheel listener: {ex}");
                        Thread.Sleep(1000);
                    }
                }
            })
            {
                IsBackground = true,
                Name = "OG Converter wheel requests"
            };
            thread.Start();
        }
    }
}
