using System;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LMReplacer
{
    public static class ClipboardManager
    {
        private const uint EM_GETSEL = 0x00B0;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hWnd, StringBuilder lpClassName, int nMaxCount);

        [DllImport("user32.dll", CharSet = CharSet.Auto)]
        private static extern IntPtr SendMessage(IntPtr hWnd, uint msg, out int wParam, out int lParam);

        public sealed class ClipboardCaptureResult
        {
            public ClipboardCaptureResult(string selectedText, bool hadSelection)
            {
                SelectedText = selectedText ?? string.Empty;
                HadSelection = hadSelection;
            }

            public string SelectedText { get; private set; }
            public bool HadSelection { get; private set; }
        }

        public static Task<ClipboardCaptureResult> CaptureSelectedTextDetailsAsync()
        {
            return CaptureSelectedTextDetailsAsync(WindowManager.GetFocusedControlHandle(), CancellationToken.None);
        }

        internal static async Task<ClipboardCaptureResult> CaptureSelectedTextDetailsAsync(IntPtr focused, CancellationToken cancellationToken)
        {
            cancellationToken.ThrowIfCancellationRequested();
            using (ClipboardSnapshot snapshot = ClipboardController.TryCaptureSnapshot(out string unavailableFormat))
            {
                cancellationToken.ThrowIfCancellationRequested();
                if (string.Equals(unavailableFormat, "FileContents", StringComparison.OrdinalIgnoreCase))
                {
                    try
                    {
                        string selection = await PinnedControlTextService.ReadSelectionAsync(focused, cancellationToken).ConfigureAwait(false);
                        return new ClipboardCaptureResult(selection, selection.Length > 0);
                    }
                    catch (Exception ex) when (!(ex is OperationCanceledException) && !(ex is UnauthorizedAccessException))
                    {
                        LoggingService.AppendToLog("Clipboard Selection Read Error", ex.ToString());
                    }
                }

                cancellationToken.ThrowIfCancellationRequested();
                if (focused != IntPtr.Zero && WindowManager.GetFocusedControlHandle() != focused)
                    throw new InvalidOperationException("The selection target is no longer active.");

                return await CopySelectedTextAsync(snapshot);
            }
        }

        private static async Task<ClipboardCaptureResult> CopySelectedTextAsync(ClipboardSnapshot snapshot)
        {
            uint expectedSequenceNumber = snapshot?.SequenceNumber ?? 0;
            ClipboardCaptureResult captureResult = new ClipboardCaptureResult(string.Empty, false);
            string clipboardMarker = Guid.NewGuid().ToString();

            try
            {
                expectedSequenceNumber = ClipboardController.SetTemporaryText(clipboardMarker);

                IntPtr targetControlHandle = WindowManager.GetFocusedControlHandle();
                if (targetControlHandle == IntPtr.Zero) targetControlHandle = WindowManager.GetForegroundWindow();

                if (IsTextEditControlWithNoSelection(targetControlHandle))
                {
                    captureResult = new ClipboardCaptureResult(string.Empty, false);
                }
                else
                {
                    ClipboardTextState copiedState = null;
                    if (targetControlHandle != IntPtr.Zero)
                    {
                        WindowManager.SendMessage(targetControlHandle, WindowManager.WM_COPY, IntPtr.Zero, IntPtr.Zero);
                        await Task.Delay(200);
                        copiedState = ClipboardController.ReadTextState();
                        expectedSequenceNumber = copiedState.SequenceNumber;
                    }

                    if (copiedState == null
                        || string.IsNullOrEmpty(copiedState.Text)
                        || copiedState.Text == clipboardMarker)
                    {
                        SendKeys.SendWait("^c");
                        await Task.Delay(200);
                        copiedState = ClipboardController.ReadTextState();
                        expectedSequenceNumber = copiedState.SequenceNumber;
                    }

                    bool hadSelection = copiedState != null
                        && !string.IsNullOrEmpty(copiedState.Text)
                        && copiedState.Text != clipboardMarker;
                    captureResult = new ClipboardCaptureResult(
                        hadSelection ? copiedState.Text : string.Empty,
                        hadSelection);
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("CaptureSelectedTextAsync Error", ex.ToString());
                throw new ClipboardOperationException("The selected text could not be copied.", ex);
            }
            finally
            {
                if (!ClipboardController.TryRestoreSnapshot(snapshot, expectedSequenceNumber) && !captureResult.HadSelection)
                    ClipboardController.TryClearIfCurrentText(clipboardMarker);
            }

            return captureResult;
        }

        private static bool IsTextEditControlWithNoSelection(IntPtr handle)
        {
            if (handle == IntPtr.Zero || !IsTextEditControl(handle))
            {
                return false;
            }

            try
            {
                int selectionStart;
                int selectionEnd;
                SendMessage(handle, EM_GETSEL, out selectionStart, out selectionEnd);
                return selectionStart == selectionEnd;
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Text Selection Probe Error", ex.Message);
                return false;
            }
        }

        private static bool IsTextEditControl(IntPtr handle)
        {
            string className = GetWindowClassName(handle);
            return className.IndexOf("EDIT", StringComparison.OrdinalIgnoreCase) >= 0
                || className.IndexOf("RichEdit", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        private static string GetWindowClassName(IntPtr handle)
        {
            if (handle == IntPtr.Zero)
            {
                return string.Empty;
            }

            StringBuilder builder = new StringBuilder(256);
            return GetClassName(handle, builder, builder.Capacity) > 0
                ? builder.ToString()
                : string.Empty;
        }
    }
}
