using BedrockLauncher.Developer;
using BedrockLauncher.Downloaders;
using Microsoft.Win32;
using NLog;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading.Tasks;
using System.Windows;

namespace BedrockLauncher.Handlers
{
    public static class RuntimeHandler
    {
        static TraceSwitch traceSwitch = new TraceSwitch("General", "Entire Application") { Level = TraceLevel.Verbose };

        private const string GamingServicesKey = @"SOFTWARE\Microsoft\GamingServices";
        private const string MultiAccountValue = "UndockedAuthEnabled";

        private static bool IsBugrockEnabled = false;
        public static bool IsBugRockOfTheWeek() => IsBugrockEnabled;
        public static async Task InitalizeBugRockOfTheWeek() => IsBugrockEnabled = await ChangelogDownloader.GetBedrockOfTheWeekStatus();

        public static void LogStartupInformation()
        {
            Trace.WriteLine("Version: " + System.Reflection.Assembly.GetEntryAssembly().GetName().Version);
            Trace.WriteLine("Git Repo: " + ThisAssembly.Git.RepositoryUrl);
            Trace.WriteLine("Git Branch: " + ThisAssembly.Git.Branch);
            Trace.WriteLine("Git Commit: " + ThisAssembly.Git.Commit);
            Trace.WriteLine("Git Sha: " + ThisAssembly.Git.Sha);
        }
        public static bool EnableDeveloperMode()
        {
            // This method now checks Developer Mode status instead of automatically enabling it
            // Users should enable Developer Mode manually through Windows Settings if they want unprivileged symbolic links
            System.Diagnostics.Trace.WriteLine("Checking Developer Mode..");
            if (IsDeveloperModeEnabled())
            {
                System.Diagnostics.Trace.WriteLine("Developer mode is enabled - Good to go.");
                return true;
            }
            else
            {
                System.Diagnostics.Trace.WriteLine("Developer mode is disabled - Please enable it in windows settings.");
                MessageBox.Show("You need to enable Developer mode in windows settings to use the launcher.", "Developer Mode Disabled");
                return false;
            }
        }

        /// <summary>
        /// Checks if developer mode is enabled on the system
        /// </summary>
        /// <returns></returns>
        public static bool IsDeveloperModeEnabled()
        {
            try
            {
                RegistryKey localKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, GetCurrentView());
                localKey = localKey.OpenSubKey("SOFTWARE\\Microsoft\\Windows\\CurrentVersion\\AppModelUnlock", false);
                if (localKey != null)
                {
                    var value = localKey.GetValue("AllowDevelopmentWithoutDevLicense");
                    return value is int intValue && intValue == 1;
                }
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine("Could not check Developer Mode status: " + ex.Message);
            }
            return false;
        }

        /// <summary>
        /// Shows a user-friendly message about enabling Developer Mode if it's not enabled
        /// </summary>
        public static void ShowDeveloperModeGuidance()
        {
            if (!IsDeveloperModeEnabled())
            {
                string message = "Please enable Developer Mode in Windows Settings:\n\n" +
                               "1. Open Windows Settings\n" +
                               "2. Go to Privacy & security → For developers\n" +
                               "3. Turn on Developer Mode\n\n" +
                               "This allows the launcher to run without requiring administrator privileges each time.";

                MessageBox.Show(message, "Enable Windows Developer Mode", MessageBoxButton.OK, MessageBoxImage.Information);
            }
        }

        /// <summary>
        /// Checks if every Xbox game signs in on its own instead of sharing the one account Gaming Services keeps
        /// signed in, which is what lets several accounts play at the same time
        /// </summary>
        /// <returns></returns>
        public static bool IsMultiAccountEnabled()
        {
            try
            {
                using RegistryKey localKey = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, GetCurrentView());
                using RegistryKey key = localKey.OpenSubKey(GamingServicesKey, false);
                return key?.GetValue(MultiAccountValue) is int intValue && intValue == 0;
            }
            catch (Exception ex)
            {
                System.Diagnostics.Trace.WriteLine("Could not check multi-account status: " + ex.Message);
            }
            return false;
        }

        /// <summary>
        /// Turns the multi-account mode on or off. Only an administrator can, so Windows asks for permission
        /// </summary>
        public static async Task SetMultiAccount(bool enabled)
        {
            string key = $"\"HKLM\\{GamingServicesKey}\" /v {MultiAccountValue}";
            ProcessStartInfo startInfo = new ProcessStartInfo("reg.exe")
            {
                Arguments = enabled ? $"add {key} /t REG_DWORD /d 0 /f /reg:64" : $"delete {key} /f /reg:64",
                UseShellExecute = true,
                Verb = "runas",
                WindowStyle = ProcessWindowStyle.Hidden
            };

            try
            {
                using (Process process = Process.Start(startInfo))
                {
                    await process.WaitForExitAsync();
                }
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                System.Diagnostics.Trace.WriteLine("Could not change multi-account status: " + ex.Message);
            }
        }

        private static RegistryView GetCurrentView()
        {
            if (RuntimeInformation.ProcessArchitecture == Architecture.X64) return RegistryView.Registry64;
            else if (RuntimeInformation.ProcessArchitecture == Architecture.X86) return RegistryView.Registry32;
            else return RegistryView.Default;
        }
        public static void ValidateOSArchitecture()
        {
            var Architecture = RuntimeInformation.OSArchitecture;
            bool canRun;
            switch (Architecture)
            {
                case Architecture.Arm:
                    ShowError("Unsupported Architexture", "This application can not run on ARM computers");
                    canRun = false;
                    break;
                case Architecture.Arm64:
                    ShowError("Unsupported Architexture", "This application can not run on ARM computers");
                    canRun = false;
                    break;
                case Architecture.X86:
                    canRun = true;
                    break;
                case Architecture.X64:
                    canRun = true;
                    break;
                default:
                    ShowError("Unsupported Architexture", "Unable to determine architexture, not supported");
                    canRun = false;
                    break;
            }

            if (!canRun) Environment.Exit(0);


            void ShowError(string title, string message)
            {
                MessageBox.Show(message, title);
            }
        }
        public static void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e) => Trace.WriteLine(e.Exception.ToString());

        /// <summary>Exceptions on non-UI threads end the process without reaching the dispatcher handler; log them first.</summary>
        public static void OnUnhandledException(object sender, UnhandledExceptionEventArgs e) =>
            Trace.WriteLine($"Unhandled exception (terminating: {e.IsTerminating}):{Environment.NewLine}{e.ExceptionObject}");

        public static void OnUnobservedTaskException(object sender, System.Threading.Tasks.UnobservedTaskExceptionEventArgs e) =>
            Trace.WriteLine($"Unobserved task exception:{Environment.NewLine}{e.Exception}");

        public static NLogTraceListener InternalTraceListener { get; set; } = new NLogTraceListener();

        public static void StartLogging()
        {
            Trace.Listeners.Add(InternalTraceListener);
            Trace.AutoFlush = true;
        }
    }
}
