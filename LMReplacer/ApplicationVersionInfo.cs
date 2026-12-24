using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Text;
using System.Windows.Forms;

namespace LMReplacer
{
    internal static class ApplicationVersionInfo
    {
        public const string AppName = "LMReplacer";
        public const string BuildDateDisplayFormat = "yyyy-MM-dd HH:mm";
        private const string UnknownVersion = "0.0.0.0";

        public static string CurrentVersion
        {
            get
            {
                string version;
                string failureMessage;
                if (TryGetCurrentVersion(out version, out failureMessage))
                {
                    return version;
                }

                WriteDiagnostic(failureMessage);
                return UnknownVersion;
            }
        }

        public static DateTime BuildTime
        {
            get
            {
                DateTime buildTime;
                string failureMessage;
                if (TryGetBuildTime(out buildTime, out failureMessage))
                {
                    return buildTime;
                }

                WriteDiagnostic(failureMessage);
                return DateTime.MinValue;
            }
        }

        public static string BuildTimestampUtcIso8601
        {
            get
            {
                DateTimeOffset timestamp;
                string failureMessage;
                return TryGetBuildTimestampUtc(out timestamp, out failureMessage)
                    ? timestamp.ToString("o", CultureInfo.InvariantCulture)
                    : string.Empty;
            }
        }

        public static string BuildDisplayText
        {
            get
            {
                DateTime buildTime = BuildTime;
                if (buildTime == DateTime.MinValue)
                {
                    return "빌드 알 수 없음";
                }

                return "빌드 " + FormatBuildTime(buildTime);
            }
        }

        public static string FormatBuildTime(DateTime buildTime)
        {
            if (buildTime == DateTime.MinValue)
            {
                return string.Empty;
            }

            return buildTime.ToString(BuildDateDisplayFormat, CultureInfo.InvariantCulture);
        }

        public static void LogCurrentBuildVersion()
        {
            try
            {
                string version;
                string versionFailure;
                bool hasVersion = TryGetCurrentVersion(out version, out versionFailure);
                DateTimeOffset buildTimestamp;
                string buildTimestampFailure;
                bool hasBuildTimestamp = TryGetBuildTimestampUtc(out buildTimestamp, out buildTimestampFailure);

                var details = new StringBuilder();
                details.AppendLine(BuildDisplayText);
                details.AppendLine(Application.ExecutablePath);
                if (hasBuildTimestamp)
                {
                    details.AppendLine("Build timestamp UTC: " + buildTimestamp.ToString("o", CultureInfo.InvariantCulture));
                }

                if (hasVersion)
                {
                    details.AppendLine("File version: " + version);
                }
                else
                {
                    details.AppendLine("Version resolution warning: " + versionFailure);
                }

                if (!hasBuildTimestamp)
                {
                    details.AppendLine("Build timestamp warning: " + buildTimestampFailure);
                }

                LoggingService.AppendToLog(
                    "Build Info",
                    details.ToString().TrimEnd());
            }
            catch (Exception ex)
            {
                WriteDiagnostic("Build info logging failed: " + ex.Message);
            }
        }

        public static bool TryGetCurrentVersion(out string version, out string failureMessage)
        {
            var failures = new List<string>();
            version = null;

            try
            {
                string fileVersion = FileVersionInfo.GetVersionInfo(Application.ExecutablePath).FileVersion;
                if (!string.IsNullOrWhiteSpace(fileVersion))
                {
                    version = fileVersion.Trim();
                    failureMessage = null;
                    return true;
                }

                failures.Add("file version was blank");
            }
            catch (Exception ex)
            {
                failures.Add("file version failed: " + ex.Message);
            }

            try
            {
                Version assemblyVersion = System.Reflection.Assembly.GetExecutingAssembly().GetName().Version;
                if (assemblyVersion != null)
                {
                    version = assemblyVersion.ToString();
                    failureMessage = null;
                    return true;
                }

                failures.Add("assembly version was blank");
            }
            catch (Exception ex)
            {
                failures.Add("assembly version failed: " + ex.Message);
            }

            version = UnknownVersion;
            failureMessage = "Could not resolve application version: " + string.Join("; ", failures.ToArray());
            return false;
        }

        public static bool TryGetBuildTime(out DateTime buildTime, out string failureMessage)
        {
            DateTimeOffset timestamp;
            if (TryGetBuildTimestampUtc(out timestamp, out failureMessage))
            {
                buildTime = timestamp.LocalDateTime;
                return true;
            }

            buildTime = DateTime.MinValue;
            return false;
        }

        public static bool TryGetBuildTimestampUtc(out DateTimeOffset buildTimestampUtc, out string failureMessage)
        {
            var failures = new List<string>();
            if (TryParseBuildTimestamp(EmbeddedBuildInfo.BuildTimestampUtc, out buildTimestampUtc))
            {
                failureMessage = null;
                return true;
            }

            failures.Add("embedded build timestamp was blank or invalid");

            try
            {
                buildTimestampUtc = new DateTimeOffset(
                    File.GetLastWriteTimeUtc(Application.ExecutablePath),
                    TimeSpan.Zero);
                failureMessage = null;
                return true;
            }
            catch (Exception ex)
            {
                failures.Add("executable last-write time failed: " + ex.Message);
            }

            buildTimestampUtc = DateTimeOffset.MinValue;
            failureMessage = "Could not resolve application build timestamp: " + string.Join("; ", failures.ToArray());
            return false;
        }

        public static bool TryParseBuildTimestamp(string rawValue, out DateTimeOffset buildTimestampUtc)
        {
            buildTimestampUtc = DateTimeOffset.MinValue;
            if (string.IsNullOrWhiteSpace(rawValue))
            {
                return false;
            }

            DateTimeOffset parsed;
            if (!DateTimeOffset.TryParse(
                rawValue.Trim(),
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out parsed))
            {
                return false;
            }

            buildTimestampUtc = parsed.ToUniversalTime();
            return true;
        }

        private static void WriteDiagnostic(string message)
        {
            if (!string.IsNullOrWhiteSpace(message))
            {
                Console.WriteLine("[ApplicationVersionInfo] " + message);
            }
        }
    }
}