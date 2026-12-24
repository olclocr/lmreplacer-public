using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Windows.Forms;

namespace LMReplacer
{
    internal static class DesignTimeHelper
    {
        public static bool IsDesignMode(Control control = null)
        {
            if (LicenseManager.UsageMode == LicenseUsageMode.Designtime)
            {
                return true;
            }

            if (control?.Site?.DesignMode == true)
            {
                return true;
            }

            return IsDesignerProcess();
        }

        private static bool IsDesignerProcess()
        {
            try
            {
                string processName = Process.GetCurrentProcess().ProcessName;

                return processName.Equals("devenv", StringComparison.OrdinalIgnoreCase)
                    || processName.Equals("XDesProc", StringComparison.OrdinalIgnoreCase)
                    || processName.StartsWith("DesignToolsServer", StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                return false;
            }
        }
    }
}
