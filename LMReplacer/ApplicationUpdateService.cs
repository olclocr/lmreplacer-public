using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using Newtonsoft.Json;

namespace LMReplacer
{
    internal enum UpdatePromptChoice
    {
        None,
        UpdateNow,
        Cancel
    }

    internal sealed class ApplicationUpdateFile
    {
        [JsonProperty("name")]
        public string Name { get; set; }

        [JsonProperty("url")]
        public string Url { get; set; }

        [JsonProperty("sha256")]
        public string Sha256 { get; set; }

        [JsonProperty("size")]
        public long Size { get; set; }
    }

    internal sealed class ApplicationUpdateInfo
    {
        [JsonProperty("app_name")]
        public string AppName { get; set; }

        [JsonProperty("latest_version")]
        public string LatestVersion { get; set; }

        [JsonProperty("published_at")]
        public string PublishedAt { get; set; }

        [JsonProperty("build_date")]
        public string BuildDate { get; set; }

        [JsonProperty("release_notes")]
        public string ReleaseNotes { get; set; }

        [JsonProperty("mandatory")]
        public bool Mandatory { get; set; }

        [JsonProperty("required_files")]
        public List<string> RequiredFiles { get; set; }

        [JsonProperty("files")]
        public List<ApplicationUpdateFile> Files { get; set; }

        [JsonIgnore]
        public bool HasRequiredFiles
        {
            get
            {
                if (RequiredFiles == null || RequiredFiles.Count == 0)
                {
                    return false;
                }

                return RequiredFiles.All(name => GetFile(name) != null);
            }
        }

        public ApplicationUpdateFile GetFile(string name)
        {
            if (Files == null || string.IsNullOrWhiteSpace(name))
            {
                return null;
            }

            return Files.FirstOrDefault(file =>
                string.Equals(file.Name, name, StringComparison.OrdinalIgnoreCase));
        }
    }

    internal sealed class ApplicationUpdateCheckResult
    {
        public string CurrentBuildDate { get; set; }
        public string LatestBuildDate { get; set; }
        public ApplicationUpdateInfo UpdateInfo { get; set; }
        public bool IsUpdateAvailable { get; set; }
        public string Message { get; set; }
        public ApplicationUpdateCheckFailureKind FailureKind { get; set; }
        public int? HttpStatusCode { get; set; }
    }

    internal sealed class ApplicationUpdateApplyResult
    {
        public bool Success { get; set; }
        public string Message { get; set; }
    }

    internal enum ApplicationUpdateCheckFailureKind
    {
        None,
        Disabled,
        LocalBuildDateUnavailable,
        Transport,
        HttpStatus,
        InvalidPayload
    }

    internal sealed class ApplicationUpdateService
    {
        private static readonly HttpClient Client = new HttpClient();
        private static readonly string[] RequiredFileNames =
        {
            "LMReplacer.exe",
            "LMReplacer.exe.config"
        };
        private readonly Action<ProcessStartInfo> _launchUpdater;

        public ApplicationUpdateService()
            : this(startInfo => Process.Start(startInfo))
        {
        }

        internal ApplicationUpdateService(Action<ProcessStartInfo> launchUpdater)
        {
            _launchUpdater = launchUpdater ?? throw new ArgumentNullException(nameof(launchUpdater));
        }

        public Task<ApplicationUpdateCheckResult> CheckForUpdateAsync(string hubUrl)
        {
            return CheckForUpdateAsync(
                hubUrl,
                TimeSpan.FromSeconds(8),
                CancellationToken.None);
        }

        public async Task<ApplicationUpdateCheckResult> CheckForUpdateAsync(
            string hubUrl,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            DateTimeOffset currentBuildUtc;
            string currentBuildFailure;
            bool hasCurrentBuild = ApplicationVersionInfo.TryGetBuildTimestampUtc(
                out currentBuildUtc,
                out currentBuildFailure);

            var result = new ApplicationUpdateCheckResult
            {
                CurrentBuildDate = hasCurrentBuild
                    ? currentBuildUtc.ToString("o", CultureInfo.InvariantCulture)
                    : string.Empty,
                IsUpdateAvailable = false
            };

            if (!hasCurrentBuild)
            {
                LoggingService.AppendToLog("Update Check Local Build Date Error", currentBuildFailure);
                result.FailureKind = ApplicationUpdateCheckFailureKind.LocalBuildDateUnavailable;
                result.Message = "현재 프로그램의 빌드 시각을 확인할 수 없습니다.";
                return result;
            }

            string baseUrl = NormalizeHubUrl(hubUrl);
            if (string.IsNullOrWhiteSpace(baseUrl))
            {
                result.FailureKind = ApplicationUpdateCheckFailureKind.Disabled;
                result.Message = "WebHub URL이 설정되어 있지 않습니다.";
                return result;
            }

            ApplicationUpdateFetchResult fetchResult;
            try
            {
                fetchResult = await FetchUpdateInfoAsync(baseUrl, timeout, cancellationToken)
                    .ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                throw;
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Update Check Transport Error", ex.ToString());
                result.FailureKind = ApplicationUpdateCheckFailureKind.Transport;
                result.Message = "WebHub에서 업데이트 정보를 가져오지 못했습니다.";
                return result;
            }

            if (!fetchResult.Success)
            {
                result.FailureKind = fetchResult.FailureKind;
                result.HttpStatusCode = fetchResult.HttpStatusCode;
                result.Message = fetchResult.Message;
                return result;
            }

            ApplicationUpdateInfo info = fetchResult.UpdateInfo;
            result.UpdateInfo = info;
            DateTimeOffset latestBuildUtc = fetchResult.BuildTimestampUtc;
            result.LatestBuildDate = latestBuildUtc.ToString("o", CultureInfo.InvariantCulture);

            if (latestBuildUtc <= currentBuildUtc)
            {
                result.Message = "현재 최신 빌드를 사용 중입니다.";
                return result;
            }

            result.IsUpdateAvailable = true;
            result.Message = "새 빌드를 사용할 수 있습니다.";
            return result;
        }
        public async Task<ApplicationUpdateApplyResult> PrepareAndLaunchUpdaterAsync(ApplicationUpdateInfo info)
        {
            if (info == null)
            {
                return Failure("업데이트 정보가 없습니다.");
            }

            if (!info.HasRequiredFiles)
            {
                return Failure("WebHub에 필요한 업데이트 파일이 모두 준비되어 있지 않습니다.");
            }

            string stageFolderName = MakeSafeFolderName(info.BuildDate);
            string stageDir = Path.Combine(SettingsService.AppFolderPath, "pending_updates", stageFolderName);
            Directory.CreateDirectory(stageDir);

            foreach (string requiredFileName in RequiredFileNames)
            {
                ApplicationUpdateFile file = info.GetFile(requiredFileName);
                if (file == null)
                {
                    return Failure("업데이트 파일을 찾을 수 없습니다: " + requiredFileName);
                }

                string targetPath = Path.Combine(stageDir, requiredFileName);
                try
                {
                    await DownloadFileAsync(file.Url, targetPath, TimeSpan.FromMinutes(3)).ConfigureAwait(false);
                }
                catch (Exception ex)
                {
                    LoggingService.AppendToLog("Update Download Error", ex.ToString());
                    return Failure("업데이트 파일 다운로드에 실패했습니다: " + requiredFileName);
                }

                if (!ValidateHash(targetPath, file.Sha256))
                {
                    LoggingService.AppendToLog(
                        "Update File Hash Invalid",
                        "File: " + requiredFileName + Environment.NewLine +
                        "Expected SHA-256: " + (file.Sha256 ?? "<missing>"));
                    return Failure("업데이트 파일 검증에 실패했습니다: " + requiredFileName);
                }
            }

            string scriptPath = Path.Combine(stageDir, "apply_update.ps1");
            File.WriteAllText(scriptPath, BuildUpdaterScript(), new UTF8Encoding(true));

            try
            {
                var startInfo = new ProcessStartInfo
                {
                    FileName = "powershell.exe",
                    Arguments = string.Format(
                        "-NoProfile -ExecutionPolicy Bypass -File {0} -ProcessId {1} -AppDir {2} -StageDir {3} -ExePath {4}",
                        Quote(scriptPath),
                        Process.GetCurrentProcess().Id,
                        Quote(AppDomain.CurrentDomain.BaseDirectory),
                        Quote(stageDir),
                        Quote(Application.ExecutablePath)),
                    UseShellExecute = false,
                    CreateNoWindow = true,
                    WindowStyle = ProcessWindowStyle.Hidden
                };
                _launchUpdater(startInfo);
                return new ApplicationUpdateApplyResult
                {
                    Success = true,
                    Message = "업데이트 적용 준비가 완료되었습니다."
                };
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Update Launch Error", ex.ToString());
                return Failure("업데이트 적용 프로세스를 시작하지 못했습니다.");
            }
        }

        private static async Task<ApplicationUpdateFetchResult> FetchUpdateInfoAsync(
            string baseUrl,
            TimeSpan timeout,
            CancellationToken cancellationToken)
        {
            string url = baseUrl + "/api/app-update";
            using (var timeoutCts = new CancellationTokenSource())
            using (var linkedCts = CancellationTokenSource.CreateLinkedTokenSource(
                cancellationToken,
                timeoutCts.Token))
            {
                if (timeout > TimeSpan.Zero)
                {
                    timeoutCts.CancelAfter(timeout);
                }

                using (var response = await Client.GetAsync(url, linkedCts.Token).ConfigureAwait(false))
                {
                    string json = await response.Content.ReadAsStringAsync().ConfigureAwait(false);
                    if (!response.IsSuccessStatusCode)
                    {
                        return ApplicationUpdateFetchResult.Failure(
                            ApplicationUpdateCheckFailureKind.HttpStatus,
                            "WebHub update request failed with HTTP " +
                            (int)response.StatusCode +
                            " " +
                            response.ReasonPhrase +
                            FormatResponseBody(json),
                            (int)response.StatusCode);
                    }

                    try
                    {
                        ApplicationUpdateInfo info = JsonConvert.DeserializeObject<ApplicationUpdateInfo>(json);
                        if (info == null)
                        {
                            return ApplicationUpdateFetchResult.Failure(
                                ApplicationUpdateCheckFailureKind.InvalidPayload,
                                "WebHub returned an invalid update manifest.",
                                null);
                        }

                        DateTimeOffset buildTimestampUtc;
                        if (!ApplicationVersionInfo.TryParseBuildTimestamp(info.BuildDate, out buildTimestampUtc))
                        {
                            return ApplicationUpdateFetchResult.Failure(
                                ApplicationUpdateCheckFailureKind.InvalidPayload,
                                "WebHub update manifest does not contain a valid build_date.",
                                null);
                        }

                        return ApplicationUpdateFetchResult.FromInfo(info, buildTimestampUtc);
                    }
                    catch (JsonException ex)
                    {
                        return ApplicationUpdateFetchResult.Failure(
                            ApplicationUpdateCheckFailureKind.InvalidPayload,
                            "WebHub returned malformed update JSON: " + ex.Message,
                            null);
                    }
                }
            }
        }

        private static async Task DownloadFileAsync(string url, string targetPath, TimeSpan timeout)
        {
            if (string.IsNullOrWhiteSpace(url))
            {
                throw new InvalidOperationException("Download URL is empty.");
            }

            string directory = Path.GetDirectoryName(targetPath);
            if (!Directory.Exists(directory))
            {
                Directory.CreateDirectory(directory);
            }

            using (var cts = new CancellationTokenSource())
            {
                cts.CancelAfter(timeout);
                using (var response = await Client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cts.Token).ConfigureAwait(false))
                {
                    response.EnsureSuccessStatusCode();
                    using (var source = await response.Content.ReadAsStreamAsync().ConfigureAwait(false))
                    using (var destination = new FileStream(targetPath, FileMode.Create, FileAccess.Write, FileShare.None))
                    {
                        await source.CopyToAsync(destination).ConfigureAwait(false);
                    }
                }
            }
        }

        private static bool ValidateHash(string filePath, string expectedSha256)
        {
            if (string.IsNullOrWhiteSpace(expectedSha256))
            {
                return false;
            }

            string normalizedExpected = expectedSha256.Trim();
            if (normalizedExpected.Length != 64 ||
                !normalizedExpected.All(Uri.IsHexDigit))
            {
                return false;
            }

            string actual = ComputeSha256(filePath);
            return string.Equals(actual, normalizedExpected, StringComparison.OrdinalIgnoreCase);
        }

        private static string ComputeSha256(string filePath)
        {
            using (var sha = SHA256.Create())
            using (var stream = File.OpenRead(filePath))
            {
                byte[] hash = sha.ComputeHash(stream);
                return BitConverter.ToString(hash).Replace("-", "").ToLowerInvariant();
            }
        }

        private const string UpdaterScriptResourceName = "LMReplacer.ApplicationUpdater.ps1";

        private static string BuildUpdaterScript()
        {
            using (Stream stream = typeof(ApplicationUpdateService).Assembly
                .GetManifestResourceStream(UpdaterScriptResourceName))
            {
                if (stream == null)
                {
                    throw new InvalidOperationException("Embedded updater script was not found.");
                }

                using (var reader = new StreamReader(stream, Encoding.UTF8, true))
                {
                    return reader.ReadToEnd();
                }
            }
        }

        private static ApplicationUpdateApplyResult Failure(string message)
        {
            return new ApplicationUpdateApplyResult
            {
                Success = false,
                Message = message
            };
        }

        private static string NormalizeHubUrl(string hubUrl)
        {
            return (hubUrl ?? string.Empty).Trim().TrimEnd('/');
        }

        private static string MakeSafeFolderName(string value)
        {
            string safe = string.IsNullOrWhiteSpace(value) ? "unknown" : value.Trim();
            foreach (char invalid in Path.GetInvalidFileNameChars())
            {
                safe = safe.Replace(invalid, '_');
            }

            return safe;
        }

        private static string Quote(string value)
        {
            return "\"" + (value ?? string.Empty).Replace("\"", "\\\"") + "\"";
        }

        private static string FormatResponseBody(string body)
        {
            if (string.IsNullOrWhiteSpace(body))
            {
                return string.Empty;
            }

            string trimmed = body.Trim();
            if (trimmed.Length > 300)
            {
                trimmed = trimmed.Substring(0, 300) + "...";
            }

            return ": " + trimmed;
        }
        private sealed class ApplicationUpdateFetchResult
        {
            public ApplicationUpdateInfo UpdateInfo { get; private set; }
            public DateTimeOffset BuildTimestampUtc { get; private set; }
            public ApplicationUpdateCheckFailureKind FailureKind { get; private set; }
            public int? HttpStatusCode { get; private set; }
            public string Message { get; private set; }
            public bool Success { get { return FailureKind == ApplicationUpdateCheckFailureKind.None; } }

            public static ApplicationUpdateFetchResult FromInfo(
                ApplicationUpdateInfo info,
                DateTimeOffset buildTimestampUtc)
            {
                return new ApplicationUpdateFetchResult
                {
                    UpdateInfo = info,
                    BuildTimestampUtc = buildTimestampUtc,
                    FailureKind = ApplicationUpdateCheckFailureKind.None
                };
            }

            public static ApplicationUpdateFetchResult Failure(
                ApplicationUpdateCheckFailureKind failureKind,
                string message,
                int? httpStatusCode)
            {
                return new ApplicationUpdateFetchResult
                {
                    FailureKind = failureKind,
                    Message = message,
                    HttpStatusCode = httpStatusCode
                };
            }
        }
    }

    internal static class ApplicationUpdateCoordinator
    {
        public static async Task HandleManualUpdateAsync(IWin32Window owner, string hubUrl)
        {
            if (string.IsNullOrWhiteSpace(hubUrl))
            {
                DiagnosticMessageBox.Show("WebHub URL을 먼저 설정해 주세요.", "업데이트", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            var service = new ApplicationUpdateService();
            ApplicationUpdateCheckResult result;
            try
            {
                result = await service.CheckForUpdateAsync(hubUrl).ConfigureAwait(true);
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Manual Update Check Error", ex.ToString());
                DiagnosticMessageBox.Show("업데이트 정보를 확인하지 못했습니다.", "업데이트", MessageBoxButtons.OK, MessageBoxIcon.Warning, exception: ex);
                return;
            }

            if (result == null)
            {
                DiagnosticMessageBox.Show("WebHub에서 업데이트 정보를 가져오지 못했습니다.", "업데이트", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            if (result.FailureKind != ApplicationUpdateCheckFailureKind.None)
            {
                DiagnosticMessageBox.Show(
                    string.IsNullOrWhiteSpace(result.Message) ? "업데이트 정보를 확인하지 못했습니다." : result.Message,
                    "업데이트",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning, details: result.FailureKind + (result.HttpStatusCode.HasValue ? " HTTP " + result.HttpStatusCode : ""));
                return;
            }

            if (!result.IsUpdateAvailable)
            {
                DiagnosticMessageBox.Show(
                    (string.IsNullOrWhiteSpace(result.Message) ? "현재 최신 빌드를 사용 중입니다." : result.Message) +
                    "\n현재 빌드: " + FormatBuildTimestampForMessage(result.CurrentBuildDate),
                    "업데이트",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            bool updatePrepared = await PromptAndPrepareUpdateAsync(owner, service, result).ConfigureAwait(true);
            if (updatePrepared)
            {
                Application.Exit();
            }
        }

        private static async Task<bool> PromptAndPrepareUpdateAsync(
            IWin32Window owner,
            ApplicationUpdateService service,
            ApplicationUpdateCheckResult result)
        {
            using (var prompt = new UpdatePromptForm(result.UpdateInfo, result.CurrentBuildDate))
            {
                DialogResult dialogResult = prompt.ShowDialog(owner);
                if (dialogResult != DialogResult.OK || prompt.Choice != UpdatePromptChoice.UpdateNow)
                {
                    return false;
                }
            }

            ApplicationUpdateApplyResult applyResult = await service.PrepareAndLaunchUpdaterAsync(result.UpdateInfo)
                .ConfigureAwait(true);
            if (!applyResult.Success)
            {
                DiagnosticMessageBox.Show(applyResult.Message, "업데이트 실패", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            DiagnosticMessageBox.Show(
                "업데이트를 적용하기 위해 프로그램을 종료합니다.\n잠시 후 새 빌드로 다시 실행됩니다.",
                "업데이트",
                MessageBoxButtons.OK,
                MessageBoxIcon.Information);
            return true;
        }

        private static string FormatBuildTimestampForMessage(string rawValue)
        {
            DateTimeOffset timestamp;
            if (!ApplicationVersionInfo.TryParseBuildTimestamp(rawValue, out timestamp))
            {
                return string.IsNullOrWhiteSpace(rawValue) ? "알 수 없음" : rawValue;
            }

            return ApplicationVersionInfo.FormatBuildTime(timestamp.LocalDateTime);
        }
    }
}
