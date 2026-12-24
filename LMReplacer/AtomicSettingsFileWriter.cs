using System;
using System.IO;
using System.Text;

namespace LMReplacer
{
    internal static class AtomicSettingsFileWriter
    {
        internal static void WriteAllText(
            string filePath,
            string content,
            string directoryErrorMessage,
            Action<Exception> reportCleanupFailure)
        {
            string directory = Path.GetDirectoryName(filePath);
            if (string.IsNullOrEmpty(directory))
            {
                throw new InvalidOperationException(directoryErrorMessage);
            }

            Directory.CreateDirectory(directory);
            string tempPath = Path.Combine(
                directory,
                "." + Path.GetFileName(filePath) + "." + Guid.NewGuid().ToString("N") + ".tmp");

            try
            {
                using (var stream = new FileStream(
                    tempPath,
                    FileMode.CreateNew,
                    FileAccess.Write,
                    FileShare.None,
                    4096,
                    FileOptions.WriteThrough))
                using (var writer = new StreamWriter(stream, Encoding.UTF8, 1024, true))
                {
                    writer.Write(content);
                    writer.Flush();
                    stream.Flush(true);
                }

                if (File.Exists(filePath))
                {
                    File.Replace(tempPath, filePath, null, true);
                }
                else
                {
                    File.Move(tempPath, filePath);
                }
            }
            finally
            {
                try
                {
                    if (File.Exists(tempPath))
                    {
                        File.Delete(tempPath);
                    }
                }
                catch (Exception cleanupError)
                {
                    reportCleanupFailure(cleanupError);
                }
            }
        }
    }
}
