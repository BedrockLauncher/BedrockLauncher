using System;
using System.ComponentModel;
using System.Diagnostics;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading.Tasks;

namespace BedrockLauncher.Handlers
{
    /// <summary>
    /// Starts the game next to other instances of it. The game finds its data through the user profile folder, so each
    /// instance is given its own; activating the package cannot do that and only brings a running game to the front.
    /// Windows lets only a process of the package start the game, so the launcher runs itself inside the package
    /// (<see cref="StartAsync"/>) and that process starts the game (<see cref="StartGame"/>).
    /// </summary>
    internal static class GdkInstance
    {
        public const string LaunchArgument = "--gdkInstance";

        private const string ProcessFileName = "process.txt";
        private static readonly TimeSpan StartTimeout = TimeSpan.FromSeconds(60);

        public static string GetRoamingPath(string userProfilePath) => Path.Combine(userProfilePath, "AppData", "Roaming");

        public static string GetLocalPath(string userProfilePath) => Path.Combine(userProfilePath, "AppData", "Local");

        /// <summary>The game still running with this user profile folder, or null. Survives a restart of the launcher.</summary>
        public static Process FindRunning(string userProfilePath)
        {
            try
            {
                string[] record = File.ReadAllText(Path.Combine(userProfilePath, ProcessFileName)).Split(' ');
                Process process = Process.GetProcessById(int.Parse(record[0]));

                // Windows reuses process ids, so the start time has to match too.
                if (process.StartTime.ToFileTimeUtc() == long.Parse(record[1]))
                    return process;

                process.Dispose();
            }
            catch (Exception ex) when (ex is IOException || ex is UnauthorizedAccessException || ex is ArgumentException ||
                ex is FormatException || ex is IndexOutOfRangeException || ex is InvalidOperationException || ex is Win32Exception)
            {
                Trace.WriteLine($"[GDK] No running instance in '{userProfilePath}': {ex.Message}");
            }

            return null;
        }

        /// <summary>Starts the game with its own user profile folder and returns its process.</summary>
        public static async Task<Process> StartAsync(string packageFamilyName, string applicationId, string executablePath, string userProfilePath, string gameArgument)
        {
            string arguments = $"{LaunchArgument} \"{executablePath}\" \"{userProfilePath}\" \"{gameArgument}\"";
            int exitCode = await RunInPackageAsync(packageFamilyName, applicationId, arguments, StartTimeout);
            if (exitCode != 0)
                throw new Win32Exception(exitCode);

            return FindRunning(userProfilePath) ??
                throw new InvalidOperationException("The game closed right after it started.");
        }

        /// <summary>Runs the launcher inside the package with these arguments and returns its exit code.</summary>
        public static async Task<int> RunInPackageAsync(string packageFamilyName, string applicationId, string arguments, TimeSpan timeout)
        {
            var activator = (IDesktopAppXActivator)new DesktopAppXActivator();

            try
            {
                activator.ActivateWithOptions(
                    $"{packageFamilyName}!{applicationId}",
                    Environment.ProcessPath,
                    arguments,
                    ActivateOptionsNonPackagedExeProcessTree,
                    0,
                    out IntPtr handle);

                try
                {
                    return await Task.Run(() => WaitForExit(handle, timeout));
                }
                finally
                {
                    CloseHandle(handle);
                }
            }
            finally
            {
                Marshal.ReleaseComObject(activator);
            }
        }

        /// <summary>Runs inside the package: starts the game and records its process. Returns 0 or the Windows error.</summary>
        public static int StartGame(string[] args)
        {
            string executablePath = args[1];
            string userProfilePath = args[2];

            var startInfo = new ProcessStartInfo(executablePath)
            {
                Arguments = args[3],
                UseShellExecute = false,
                WorkingDirectory = Path.GetDirectoryName(executablePath)
            };
            startInfo.Environment["USERPROFILE"] = userProfilePath;
            startInfo.Environment["APPDATA"] = GetRoamingPath(userProfilePath);

            try
            {
                using Process process = Process.Start(startInfo);
                File.WriteAllText(Path.Combine(userProfilePath, ProcessFileName), $"{process.Id} {process.StartTime.ToFileTimeUtc()}");
                return 0;
            }
            catch (Win32Exception ex)
            {
                return ex.NativeErrorCode;
            }
        }

        public static void BringToFront(Process process)
        {
            if (IsIconic(process.MainWindowHandle)) ShowWindow(process.MainWindowHandle, ShowWindowRestore);
            SetForegroundWindow(process.MainWindowHandle);
        }

        private static int WaitForExit(IntPtr handle, TimeSpan timeout)
        {
            if (WaitForSingleObject(handle, (int)timeout.TotalMilliseconds) != 0)
                throw new TimeoutException($"The game did not start within {timeout.TotalSeconds:0} seconds.");

            if (!GetExitCodeProcess(handle, out int exitCode))
                throw new Win32Exception();

            return exitCode;
        }

        // DAXAO_NONPACKAGED_EXE | DAXAO_NONPACKAGED_EXE_PROCESS_TREE: what the game starts stays in the package too.
        private const uint ActivateOptionsNonPackagedExeProcessTree = 2 | 4;
        private const int ShowWindowRestore = 9;

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern uint WaitForSingleObject(IntPtr handle, int milliseconds);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool GetExitCodeProcess(IntPtr process, out int exitCode);

        [DllImport("kernel32.dll", SetLastError = true)]
        private static extern bool CloseHandle(IntPtr handle);

        [DllImport("user32.dll")]
        private static extern bool IsIconic(IntPtr window);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr window, int command);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr window);

        [ComImport, Guid("F158268A-D5A5-45CE-99CF-00D6C3F3FC0A"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
        private interface IDesktopAppXActivator
        {
            void Activate(
                [MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
                [MarshalAs(UnmanagedType.LPWStr)] string executable,
                [MarshalAs(UnmanagedType.LPWStr)] string arguments,
                out IntPtr process);

            void ActivateWithOptions(
                [MarshalAs(UnmanagedType.LPWStr)] string appUserModelId,
                [MarshalAs(UnmanagedType.LPWStr)] string executable,
                [MarshalAs(UnmanagedType.LPWStr)] string arguments,
                uint options,
                uint parentProcessId,
                out IntPtr process);
        }

        [ComImport, Guid("168EB462-775F-42AE-9111-D714B2306C2E")]
        private class DesktopAppXActivator
        {
        }
    }
}
