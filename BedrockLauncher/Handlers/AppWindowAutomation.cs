using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Windows.Automation;

namespace BedrockLauncher.Handlers
{
    internal static class AppWindowAutomation
    {
        /// <summary>
        /// The open windows of a Windows app. The others are not searched, because Windows suspends minimized apps and
        /// looking for something inside one of them takes many seconds.
        /// </summary>
        public static List<AutomationElement> GetWindows(string processName)
        {
            int[] processIds = Process.GetProcessesByName(processName).Select(process =>
            {
                using (process) return process.Id;
            }).ToArray();

            return AutomationElement.RootElement
                .FindAll(TreeScope.Children, new PropertyCondition(AutomationElement.ClassNameProperty, "ApplicationFrameWindow"))
                .Cast<AutomationElement>()
                .Where(window => processIds.Any(id =>
                    window.FindFirst(TreeScope.Children, new PropertyCondition(AutomationElement.ProcessIdProperty, id)) != null))
                .ToList();
        }

        public static AutomationElement Find(AutomationElement parent, string automationId) =>
            parent.FindFirst(TreeScope.Descendants, new PropertyCondition(AutomationElement.AutomationIdProperty, automationId));
    }
}
