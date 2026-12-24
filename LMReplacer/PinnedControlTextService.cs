using System;
using System.Diagnostics;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace LMReplacer
{
    internal sealed class PinnedControlReference
    {
        public long RootHandle { get; set; }
        public int ProcessId { get; set; }
        public int ElementProcessId { get; set; }
        public long ProcessStartedUtcTicks { get; set; }
        public int[] RuntimeId { get; set; }
        public int NativeHandle { get; set; }
        public string ProcessName { get; set; }
        public string WindowTitle { get; set; }
        public string WindowClass { get; set; }
        public PinnedControlIdentity Control { get; set; }
        public PinnedControlIdentity[] Ancestors { get; set; }
        public int? WindowOffsetX { get; set; }
        public int? WindowOffsetY { get; set; }
    }

    internal sealed class PinnedControlIdentity
    {
        public string AutomationId { get; set; }
        public string ClassName { get; set; }
        public string FrameworkId { get; set; }
        public int ControlTypeId { get; set; }
    }

    internal enum PinnedControlOperation
    {
        Capture, Read, Restore, ReadWithRestore, Recapture, ReadWithRecapture, ReadSelection
    }

    internal sealed class PinnedControlRequest
    {
        public PinnedControlOperation Operation { get; set; }
        public PinnedControlReference Target { get; set; }
        public long RootHandle { get; set; }
        public long FocusedHandle { get; set; }
        public int X { get; set; }
        public int Y { get; set; }
    }

    internal sealed class PinnedControlResponse
    {
        public PinnedControlReference Target { get; set; }
        public string Text { get; set; }
        public string Error { get; set; }
        public bool CanRecaptureAtPoint { get; set; }
        public bool RecapturedAtPoint { get; set; }
        public bool SelectionBlocked { get; set; }
    }

    internal sealed class PinnedControlTextException : InvalidOperationException
    {
        public bool CanRecaptureAtPoint { get; }
        public PinnedControlTextException(string message, bool canRecaptureAtPoint) : base(message)
        { CanRecaptureAtPoint = canRecaptureAtPoint; }
    }

    internal delegate Task<PinnedControlResponse> PinnedControlCaptureScope(Func<Task<PinnedControlResponse>> capture);

    internal static class PinnedControlTextService
    {
        internal const string WorkerArgument = "--pinned-control-text-worker";

        public static Task<PinnedControlResponse> CaptureAsync(IntPtr root, System.Drawing.Point point, CancellationToken cancellationToken)
        {
            return ExchangeAsync(new PinnedControlRequest { RootHandle = root.ToInt64(), X = point.X, Y = point.Y }, cancellationToken);
        }

        public static async Task<string> ReadSelectionAsync(IntPtr focused, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            if (focused == IntPtr.Zero || WindowManager.GetFocusedControlHandle() != focused)
                throw new InvalidOperationException("선택한 텍스트의 입력 창을 확인할 수 없습니다.");

            var response = await ExchangeAsync(new PinnedControlRequest
            {
                Operation = PinnedControlOperation.ReadSelection,
                FocusedHandle = focused.ToInt64()
            }, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            if (WindowManager.GetFocusedControlHandle() != focused)
                throw new InvalidOperationException("선택한 텍스트를 읽는 중 입력 창이 변경됐습니다.");
            return response.Text;
        }

        public static async Task<string> ReadAsync(PinnedControlReference target, CancellationToken cancellationToken)
        {
            if (target == null)
                throw new InvalidOperationException("{pin}을 사용하려면 텍스트박스에 pin을 다시 지정하세요.");

            PinnedControlResponse response = await ExchangeAsync(new PinnedControlRequest
            { Operation = PinnedControlOperation.Read, Target = target }, cancellationToken).ConfigureAwait(false);
            return response.Text ?? string.Empty;
        }

        public static Task<PinnedControlResponse> RestoreAsync(PinnedControlReference target, CancellationToken cancellationToken)
        {
            return RestoreCoreAsync(target, false, null, cancellationToken);
        }

        public static Task<PinnedControlResponse> ReadWithRestoreAsync(PinnedControlReference target, CancellationToken cancellationToken)
        {
            return RestoreCoreAsync(target, true, null, cancellationToken);
        }

        public static Task<PinnedControlResponse> RestoreWithCaptureScopeAsync(PinnedControlReference target, bool readText,
            PinnedControlCaptureScope captureScope, CancellationToken cancellationToken)
        {
            return RestoreCoreAsync(target, readText, captureScope, cancellationToken);
        }

        private static async Task<PinnedControlResponse> RestoreCoreAsync(PinnedControlReference target, bool readText,
            PinnedControlCaptureScope captureScope, CancellationToken cancellationToken)
        {
            bool hasPoint = target?.WindowOffsetX != null && target.WindowOffsetY != null;
            try
            {
                return await ExchangeAsync(new PinnedControlRequest { Target = target,
                    Operation = readText ? PinnedControlOperation.ReadWithRestore : PinnedControlOperation.Restore },
                    cancellationToken).ConfigureAwait(captureScope != null);
            }
            catch (PinnedControlTextException ex) when (hasPoint && ex.CanRecaptureAtPoint)
            {
                LoggingService.AppendToLog("Pinned Control Coordinate Recapture", ex.Message);
            }
            catch (TimeoutException ex) when (hasPoint)
            {
                LoggingService.AppendToLog("Pinned Control Coordinate Recapture", ex.Message);
            }
            cancellationToken.ThrowIfCancellationRequested();
            Func<Task<PinnedControlResponse>> capture = () => ExchangeAsync(new PinnedControlRequest { Target = target,
                Operation = readText ? PinnedControlOperation.ReadWithRecapture : PinnedControlOperation.Recapture }, cancellationToken);
            // A panel scope is invoked on the initiating UI context; headless callers have no panel overlays to hide.
            return await (captureScope == null ? capture() : captureScope(capture)).ConfigureAwait(false);
        }

        public static async Task<string> ReadSavedAsync(CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var settingsService = new MainPanelSettingsService();
            MainPanelSettings saved = settingsService.Load();
            if (!saved.CapturePanelPinned || saved.PinnedTextTarget == null)
                throw new InvalidOperationException("{pin}을 사용하려면 메인패널에서 텍스트박스에 pin을 지정하세요.");
            string identity = JsonConvert.SerializeObject(saved.PinnedTextTarget);
            var response = await ReadWithRestoreAsync(saved.PinnedTextTarget, cancellationToken).ConfigureAwait(false);
            cancellationToken.ThrowIfCancellationRequested();
            MainPanelSettings current = settingsService.Load();
            if (!current.CapturePanelPinned || identity != JsonConvert.SerializeObject(current.PinnedTextTarget))
                throw new InvalidOperationException("pin 대상이 변경됐습니다. 프롬프트를 다시 실행하세요.");
            // With no panel owner, leave settings writes to the existing UI owner. The durable selector remains usable.
            return response.Text;
        }

        private static async Task<PinnedControlResponse> ExchangeAsync(PinnedControlRequest request, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            bool readingSelection = request.Operation == PinnedControlOperation.ReadSelection;
            var start = new ProcessStartInfo(Assembly.GetExecutingAssembly().Location, WorkerArgument)
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardInput = true,
                RedirectStandardOutput = true,
                StandardOutputEncoding = Encoding.UTF8
            };
            using (var process = new Process { StartInfo = start })
            {
                process.Start();
                Task<string> output = process.StandardOutput.ReadToEndAsync();
                try
                {
                    await process.StandardInput.WriteLineAsync(JsonConvert.SerializeObject(request)).ConfigureAwait(false);
                    process.StandardInput.Close();
                    using (var limit = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
                    {
                        Task expired = Task.Delay(TimeSpan.FromSeconds(4), limit.Token);
                        Task completed = await Task.WhenAny(output, expired).ConfigureAwait(false);
                        cancellationToken.ThrowIfCancellationRequested();
                        if (completed != output)
                            throw new TimeoutException(readingSelection
                                ? "선택한 텍스트 읽기 시간이 초과됐습니다."
                                : "pin 텍스트를 읽는 시간이 초과됐습니다. 대상 앱의 응답을 확인하고 다시 시도하세요.");
                        limit.Cancel();
                    }
                    string json = await output.ConfigureAwait(false);
                    PinnedControlResponse response = JsonConvert.DeserializeObject<PinnedControlResponse>(json);
                    if (readingSelection && response?.SelectionBlocked == true)
                        throw new UnauthorizedAccessException("비밀번호 입력란은 복사할 수 없습니다.");
                    bool needsText = readingSelection || request.Operation == PinnedControlOperation.Read || request.Operation == PinnedControlOperation.ReadWithRestore
                        || request.Operation == PinnedControlOperation.ReadWithRecapture;
                    bool needsTarget = !readingSelection && request.Operation != PinnedControlOperation.Read;
                    if (response == null || (string.IsNullOrEmpty(response.Error) &&
                        ((needsTarget && response.Target == null) || (needsText && response.Text == null))))
                        throw new InvalidOperationException(readingSelection ? "선택한 텍스트 읽기 결과가 올바르지 않습니다." : "pin 읽기 프로세스가 올바른 결과를 반환하지 않았습니다.");
                    if (!string.IsNullOrEmpty(response.Error))
                        throw new PinnedControlTextException(response.Error, response.CanRecaptureAtPoint);
                    return response;
                }
                finally
                {
                    // Only the process created for this exchange is terminated.
                    if (!process.HasExited) process.Kill();
                    process.WaitForExit();
                    await output.ConfigureAwait(false);
                }
            }
        }
    }
}
