using System;
using System.Diagnostics;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

namespace BedrockLauncher.Handlers
{
    /// <summary>
    /// Removes an account from Windows through the accounts page of Windows Settings, the only place that can do it: what
    /// Windows offers to apps signs the account out of the app but keeps it on the PC.
    /// </summary>
    internal static class AccountRemovalAutomation
    {
        private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(200);

        /// <summary>Opens the page and removes the account. Returns the window, or null when it was cancelled first.</summary>
        public static AutomationElement Remove(string userName, CancellationToken cancellationToken)
        {
            Process.Start(new ProcessStartInfo("ms-settings:emailandaccounts") { UseShellExecute = true })?.Dispose();

            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    foreach (AutomationElement window in AppWindowAutomation.GetWindows("SystemSettings"))
                    {
                        if (RemoveStep(window, userName, cancellationToken)) return window;
                    }
                }
                catch (Exception ex) when (ex is ElementNotAvailableException || ex is ElementNotEnabledException ||
                    ex is InvalidOperationException || ex is COMException)
                {
                    // The page changed while it was being read, so the next round reads it again.
                }

                Thread.Sleep(PollInterval);
            }

            return null;
        }

        public static void Close(AutomationElement window)
        {
            try
            {
                ((WindowPattern)window.GetCurrentPattern(WindowPattern.Pattern)).Close();
            }
            catch (Exception ex) when (ex is ElementNotAvailableException || ex is InvalidOperationException || ex is COMException)
            {
                Trace.WriteLine($"Windows Settings could not be closed: {ex.Message}");
            }
        }

        private static bool RemoveStep(AutomationElement window, string userName, CancellationToken cancellationToken)
        {
            AutomationElement header = window
                .FindAll(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, "EntityItemButton"))
                .Cast<AutomationElement>()
                .FirstOrDefault(item => IsUser(item, userName));
            if (header == null) return false;

            var expander = (ExpandCollapsePattern)header.GetCurrentPattern(ExpandCollapsePattern.Pattern);
            if (expander.Current.ExpandCollapseState != ExpandCollapseState.Expanded)
            {
                expander.Expand();
                return false;
            }

            // The button belongs to this account's card, so the question it opens can only be about this account.
            AutomationElement card = TreeWalker.ControlViewWalker.GetParent(header);
            if (cancellationToken.IsCancellationRequested || !Press(card, "SystemSettings_Users_RemoveUser_Button")) return false;

            for (int i = 0; i < 20 && !cancellationToken.IsCancellationRequested; i++)
            {
                Thread.Sleep(PollInterval);
                if (Press(window, "SystemSettings_Users_RemoveUser_ConfirmButton")) return true;
            }

            return false;
        }

        private static bool Press(AutomationElement parent, string automationId)
        {
            AutomationElement button = AppWindowAutomation.Find(parent, automationId);
            if (button == null) return false;

            ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            return true;
        }

        private static bool IsUser(AutomationElement header, string userName) =>
            header.FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.Text))
                .Cast<AutomationElement>()
                .Any(text => string.Equals(text.Current.Name.Trim(), userName, StringComparison.OrdinalIgnoreCase));
    }
}
