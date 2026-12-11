using System;
using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows;

namespace OgConverter
{
    public partial class App : Application
    {
        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        [DllImport("kernel32.dll")]
        private static extern bool AttachConsole(int dwProcessId);
        private const int ATTACH_PARENT_PROCESS = -1;

        private const int SW_RESTORE = 9;

        protected override void OnStartup(StartupEventArgs e)
        {
            // Before anything else: the services, the UI and the command-line modes below all use the Windows implementations
            Platform.Windows.WindowsPlatform.Register();

            AttachConsole(ATTACH_PARENT_PROCESS);

            AppDomain.CurrentDomain.UnhandledException += (s, args) =>
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.Error.WriteLine($"[OG Converter Fatal Error]: {args.ExceptionObject}");
                Console.ResetColor();
            };

            DispatcherUnhandledException += (s, args) =>
            {
                Console.ForegroundColor = ConsoleColor.Red;
                Console.Error.WriteLine($"[OG Converter UI Exception]: {args.Exception}");
                Console.ResetColor();
                MessageBox.Show($"Startup Error:\n{args.Exception.Message}\n\n{args.Exception.StackTrace}", "OG Converter Error", MessageBoxButton.OK, MessageBoxImage.Error);
            };

            if (e.Args.Length > 0 && e.Args[0] == "--test")
            {
                // Headless: report and exit with a code instead of showing an error dialog nobody can close
                int exitCode = 0;
                string templateTestDir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "og-template-test-" + Guid.NewGuid().ToString("N")[..8]);
                Tests.TemplateVerification.IsolateTemplatesFolder(templateTestDir);
                try
                {
                    // "--test markdown,everyday" runs just those sections
                    string[]? only = e.Args.Length > 1 ? e.Args[1].Split(',', StringSplitOptions.RemoveEmptyEntries) : null;
                    Task.Run(async () => await Tests.VerificationRunner.RunSelfTestAsync(only, Tests.WindowsSelfTests.Suites)).GetAwaiter().GetResult();
                    // Renders WPF visuals, so it runs here on the UI (STA) thread
                    if (only == null) Tests.TemplateVerification.Run(templateTestDir);
                }
                catch (Exception ex)
                {
                    Console.Error.WriteLine($"SELF-TEST FAILED: {ex}");
                    exitCode = 1;
                }
                Shutdown(exitCode);
                return;
            }

            if (e.Args.Length > 0 && e.Args[0] == "--convert")
            {
                // On the UI thread, like a job started from the wheel
                Dispatcher.InvokeAsync(async () => Shutdown(await CommandLine.ConvertAsync(e.Args)));
                return;
            }

            if (e.Args.Length > 1 && e.Args[0] == "--snapshot")
            {
                Tests.SnapshotRunner.Run(e.Args[1]);
                Shutdown();
                return;
            }

            // A wheel request from Send To, a shortcut, --wheel or files dropped on the exe goes to the running
            // instance, which keeps its hooks, tray and work; only a launch nobody answered is replaced below.
            var wheelRequest = Services.WheelForwarder.ParseRequest(e.Args);
            if (wheelRequest is { } request)
            {
                string? missing = null;
                foreach (string path in request.Paths)
                {
                    if (!System.IO.File.Exists(path) && !System.IO.Directory.Exists(path)) { missing = path; break; }
                }
                if (missing != null)
                {
                    Console.Error.WriteLine($"Not found: {missing}");
                    Shutdown(2);
                    return;
                }
                if (Services.WheelForwarder.TrySend(request.Paths, request.Mode))
                {
                    Shutdown(0);
                    return;
                }
            }

            // Replace a previous background instance of this same exe so the new one launches cleanly.
            // Other copies (a different build folder, a running self-test) are left alone.
            var currentProcess = Process.GetCurrentProcess();
            string? currentPath = Environment.ProcessPath;
            foreach (var p in Process.GetProcessesByName(currentProcess.ProcessName))
            {
                try
                {
                    if (p.Id == currentProcess.Id) continue;
                    if (!string.Equals(p.MainModule?.FileName, currentPath, StringComparison.OrdinalIgnoreCase)) continue;
                    p.Kill();
                    p.WaitForExit(1000);
                }
                catch { }
            }

            if (Array.IndexOf(e.Args, Services.InstallService.UninstallArg) >= 0)
            {
                RunUninstall(quiet: Array.IndexOf(e.Args, "--quiet") >= 0);
                Shutdown();
                return;
            }

            // The Store package is installed and updated by Windows, so there's no self-update leftover or Apps & features entry to tend.
            if (!Services.PackageService.IsPackaged)
            {
                Services.UpdateService.CleanupAfterUpdate();
                Services.InstallService.RefreshUninstallEntryVersion();
                // Installs made before this version (or by Settings > Install) get the Send To entry too
                Services.InstallService.EnsureSendToShortcut();
            }

            base.OnStartup(e);

            var main = new MainWindow { JustInstalled = Array.IndexOf(e.Args, Services.InstallService.JustInstalledArg) >= 0 };
            MainWindow = main;
            bool background = Array.IndexOf(e.Args, Services.InstallService.BackgroundArg) >= 0 || Services.PackageService.LaunchedByStartupTask;
            if (background || wheelRequest != null)
            {
                // Started with Windows (Run entry, or the Store package's startup task): stay in the tray.
                // A wheel request also opens without the dashboard; only the wheel itself is wanted.
                // Hooks and the tray icon need the window handle, not a visible window.
                main.StartHidden();
            }
            else
            {
                main.Show();
            }

            if (wheelRequest is { } shown) main.ShowWheelFor(shown.Paths, shown.Mode);

            // Now that the window exists, take wheel requests from later launches (Send To, --wheel, a second click)
            Services.WheelForwarder.StartServer(Dispatcher, main.ShowWheelFor);
        }

        private static void RunUninstall(bool quiet)
        {
            if (!quiet)
            {
                var answer = MessageBox.Show(
                    "Remove OG Converter from this PC?\n\nYour settings and wheel templates in %AppData%\\OGConverter are kept.",
                    "Uninstall OG Converter", MessageBoxButton.OKCancel, MessageBoxImage.Question);
                if (answer != MessageBoxResult.OK) return;
            }

            try
            {
                Services.InstallService.Uninstall();
                if (!quiet) MessageBox.Show("OG Converter has been removed.", "Uninstall OG Converter", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            catch (Exception ex)
            {
                if (!quiet) MessageBox.Show($"Couldn't finish removing OG Converter:\n{ex.Message}", "Uninstall OG Converter", MessageBoxButton.OK, MessageBoxImage.Warning);
            }
        }
    }
}
