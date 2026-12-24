using System;
using System.IO;

namespace LMReplacer
{
    internal static class FailedSettingsFileRecovery
    {
        internal static string Quarantine(
            string filePath,
            Action<string> recordRecovery,
            Action<Exception> reportFailure)
        {
            try
            {
                string backupPath = filePath
                    + ".load-failed-"
                    + DateTime.UtcNow.ToString("yyyyMMddTHHmmssfffZ")
                    + "-"
                    + Guid.NewGuid().ToString("N").Substring(0, 8)
                    + ".bak";

                File.Move(filePath, backupPath);
                recordRecovery(backupPath);
                return backupPath;
            }
            catch (Exception backupError)
            {
                reportFailure(backupError);
                return null;
            }
        }

        internal static void EnsureCanReplace(
            string filePath,
            string recoveryBackupPath,
            string failureMessage)
        {
            if (!File.Exists(filePath)
                && !string.IsNullOrEmpty(recoveryBackupPath)
                && File.Exists(recoveryBackupPath))
            {
                return;
            }

            throw new IOException(
                failureMessage);
        }
    }
}
