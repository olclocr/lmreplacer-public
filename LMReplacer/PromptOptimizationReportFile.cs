using System;
using System.IO;
using System.Text;

namespace LMReplacer
{
    internal static class PromptOptimizationReportFile
    {
        internal static string CreatePath()
        {
            string timestamp = DateTime.Now.ToString("yyyyMMdd_HHmmss");
            return Path.Combine(AppDomain.CurrentDomain.BaseDirectory, $"OptimizationReport_{timestamp}.md");
        }

        internal static void Write(string path, string report)
        {
            File.WriteAllText(path, report, Encoding.UTF8);
        }
    }
}
