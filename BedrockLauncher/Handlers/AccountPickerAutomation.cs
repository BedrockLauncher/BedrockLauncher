using System;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Automation;

namespace BedrockLauncher.Handlers
{
    /// <summary>
    /// Answers the Xbox window for the user. Windows has no other way to change the current Xbox account, and the profile
    /// already says which one to use. Anything unexpected, such as a password, is left for the user to answer.
    /// </summary>
    internal static class AccountPickerAutomation
    {
        private static readonly TimeSpan PollInterval = TimeSpan.FromMilliseconds(100);

        /// <summary>Chooses the account and confirms it, or keeps waiting for its window until it is cancelled.</summary>
        public static void Answer(string userName, CancellationToken cancellationToken)
        {
            bool isChosen = false;

            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    foreach (AutomationElement window in AppWindowAutomation.GetWindows("XboxIdp"))
                    {
                        if (AppWindowAutomation.Find(window, "XblLogo") == null) continue;

                        if (!isChosen) isChosen = Choose(window, userName);
                        else if (Confirm(window, userName)) return;
                    }
                }
                catch (Exception ex) when (ex is ElementNotAvailableException || ex is ElementNotEnabledException ||
                    ex is InvalidOperationException || ex is COMException)
                {
                    // The window changed while it was being read, so the next round reads it again.
                }

                cancellationToken.WaitHandle.WaitOne(PollInterval);
            }
        }

        private static bool Choose(AutomationElement window, string userName)
        {
            AutomationElement account = AppWindowAutomation.Find(window, "ExistingAccounts")?
                .FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.ListItem))
                .Cast<AutomationElement>()
                .FirstOrDefault(item => IsUser(item.Current.Name.Split('\n')[0], userName));
            AutomationElement button = AppWindowAutomation.Find(window, "ContinueButton");
            if (account == null || button == null) return false;

            ((SelectionItemPattern)account.GetCurrentPattern(SelectionItemPattern.Pattern)).Select();
            ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            return true;
        }

        private static bool Confirm(AutomationElement window, string userName)
        {
            AutomationElement button = AppWindowAutomation.Find(window, "AcceptButton");
            if (button == null || button.Current.IsOffscreen || !IsUser(AppWindowAutomation.Find(window, "UserInfo")?.Current.Name, userName)) return false;

            ((InvokePattern)button.GetCurrentPattern(InvokePattern.Pattern)).Invoke();
            return true;
        }

        private static bool IsUser(string text, string userName) =>
            string.Equals(text?.Trim(), userName, StringComparison.OrdinalIgnoreCase);
    }
}
