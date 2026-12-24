﻿﻿﻿﻿using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace LMReplacer
{
    public static class ClipboardController
    {
        private const int ClipboardRetryCount = 10;
        private const int ClipboardRetryDelayMilliseconds = 100;
        private const int SnapshotCaptureAttempts = 3;

        [DllImport("user32.dll")]
        private static extern uint GetClipboardSequenceNumber();

        public static string GetText()
        {
            try
            {
                return RunOnSta(
                    "read clipboard text",
                    () => Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty);
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Clipboard Get Error", ex.Message);
                return string.Empty;
            }
        }

        public static bool SetText(string text)
        {
            try
            {
                RunOnSta(
                    "set clipboard text",
                    () =>
                    {
                        SetTextCore(text ?? string.Empty);
                        return true;
                    });
                return true;
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Clipboard Set Error", ex.Message);
                return false;
            }
        }

        internal static ClipboardSnapshot TryCaptureSnapshot(out string unavailableFormat)
        {
            unavailableFormat = null;
            try
            {
                return CaptureSnapshot();
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                unavailableFormat = (ex as ClipboardOperationException)?.UnavailableFormat;
                LoggingService.AppendToLog("Clipboard Snapshot Capture Error", ex.ToString());
                return null;
            }
        }

        internal static bool TryRestoreSnapshot(ClipboardSnapshot snapshot, uint expectedSequenceNumber)
        {
            if (snapshot == null)
                return false;

            try
            {
                if (RestoreSnapshot(snapshot, expectedSequenceNumber) == ClipboardRestoreResult.Restored)
                    return true;

                LoggingService.AppendToLog("Clipboard Snapshot Restore Skipped",
                    "The clipboard changed. The newer contents were preserved.");
            }
            catch (Exception ex) when (!(ex is OperationCanceledException))
            {
                LoggingService.AppendToLog("Clipboard Snapshot Restore Error", ex.ToString());
            }

            return false;
        }

        internal static ClipboardSnapshot CaptureSnapshot()
        {
            return RunOnSta(
                "capture clipboard snapshot",
                () =>
                {
                    ClipboardOperationException lastSequenceFailure = null;
                    for (int attempt = 0; attempt < SnapshotCaptureAttempts; attempt++)
                    {
                        uint sequenceBefore = GetRequiredSequenceNumber();
                        ClipboardSnapshot snapshot = MaterializeSnapshot(sequenceBefore);
                        uint sequenceAfter = GetRequiredSequenceNumber();
                        if (sequenceBefore == sequenceAfter)
                        {
                            return snapshot;
                        }

                        snapshot.Dispose();
                        lastSequenceFailure = new ClipboardOperationException(
                            "The clipboard changed while LMReplacer was capturing it.");
                    }

                    throw lastSequenceFailure ?? new ClipboardOperationException(
                        "The clipboard could not be captured in a stable state.");
                });
        }

        internal static ClipboardTextState ReadTextState()
        {
            return RunOnSta(
                "read clipboard text state",
                () =>
                {
                    uint sequenceBefore = GetRequiredSequenceNumber();
                    string text = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
                    uint sequenceAfter = GetRequiredSequenceNumber();
                    if (sequenceBefore != sequenceAfter)
                    {
                        throw new ClipboardOperationException(
                            "The clipboard changed while LMReplacer was reading copied text.");
                    }

                    return new ClipboardTextState(text, sequenceAfter);
                });
        }

        internal static uint SetTemporaryText(string text)
        {
            return RunOnSta(
                "write temporary clipboard text",
                () =>
                {
                    string clipboardText = text ?? string.Empty;
                    string lastWrittenText = string.Empty;
                    for (int attempt = 0; attempt < ClipboardRetryCount; attempt++)
                    {
                        SetTextCore(clipboardText);
                        Thread.Sleep(ClipboardRetryDelayMilliseconds);

                        string writtenText = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
                        lastWrittenText = writtenText;
                        if (AreClipboardTextsEquivalent(writtenText, clipboardText))
                        {
                            return GetRequiredSequenceNumber();
                        }
                    }

                    throw new ClipboardOperationException(
                        "The temporary clipboard text could not be verified. "
                        + $"ExpectedLength={clipboardText.Length}, ActualLength={lastWrittenText.Length}.");
                });
        }

        internal static void EnsureTemporaryTextCurrent(
            string expectedText,
            uint expectedSequenceNumber)
        {
            RunOnSta(
                "verify temporary clipboard text",
                () =>
                {
                    uint currentSequenceNumber = GetRequiredSequenceNumber();
                    if (currentSequenceNumber != expectedSequenceNumber)
                    {
                        throw new ClipboardOperationException(
                            "The clipboard changed before paste. Paste was canceled.");
                    }

                    string currentText = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
                    if (!AreClipboardTextsEquivalent(currentText, expectedText ?? string.Empty))
                    {
                        throw new ClipboardOperationException(
                            "The generated clipboard text changed before paste. Paste was canceled.");
                    }

                    return true;
                });
        }

        internal static ClipboardRestoreResult RestoreSnapshot(
            ClipboardSnapshot snapshot,
            uint expectedSequenceNumber)
        {
            if (snapshot == null)
            {
                throw new ArgumentNullException(nameof(snapshot));
            }

            return RunOnSta(
                "restore clipboard snapshot",
                () =>
                {
                    uint currentSequenceNumber = GetRequiredSequenceNumber();
                    if (currentSequenceNumber != expectedSequenceNumber)
                    {
                        return ClipboardRestoreResult.SkippedBecauseClipboardChanged;
                    }

                    if (snapshot.IsEmpty)
                    {
                        ClearClipboardWithRetry();
                    }
                    else
                    {
                        Clipboard.SetDataObject(
                            snapshot.GetDataObject(),
                            true,
                            ClipboardRetryCount,
                            ClipboardRetryDelayMilliseconds);
                    }

                    VerifyRestoredSnapshot(snapshot);
                    return ClipboardRestoreResult.Restored;
                });
        }

        internal static bool TryClearIfCurrentText(string expectedText)
        {
            try
            {
                return RunOnSta(
                    "clear temporary clipboard text",
                    () =>
                    {
                        string expected = expectedText ?? string.Empty;
                        string currentText = Clipboard.ContainsText() ? Clipboard.GetText() : string.Empty;
                        if (!AreClipboardTextsEquivalent(currentText, expected))
                        {
                            return false;
                        }

                        ClearClipboardWithRetry();
                        return true;
                    });
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Clipboard Temporary Cleanup Error", ex.Message);
                return false;
            }
        }

        private static ClipboardSnapshot MaterializeSnapshot(uint sequenceNumber)
        {
            return ClipboardSnapshotFactory.Create(Clipboard.GetDataObject(), sequenceNumber);
        }

        private static void SetTextCore(string text)
        {
            if (text.Length == 0)
            {
                ClearClipboardWithRetry();
                return;
            }

            Clipboard.SetDataObject(
                text,
                true,
                ClipboardRetryCount,
                ClipboardRetryDelayMilliseconds);
        }

        private static void ClearClipboardWithRetry()
        {
            Exception lastFailure = null;
            for (int attempt = 0; attempt < ClipboardRetryCount; attempt++)
            {
                try
                {
                    Clipboard.Clear();
                    return;
                }
                catch (ExternalException ex)
                {
                    lastFailure = ex;
                    if (attempt + 1 < ClipboardRetryCount)
                    {
                        Thread.Sleep(ClipboardRetryDelayMilliseconds);
                    }
                }
            }

            throw new ClipboardOperationException("The clipboard remained busy while clearing it.", lastFailure);
        }

        private static void VerifyRestoredSnapshot(ClipboardSnapshot snapshot)
        {
            IDataObject restoredData = Clipboard.GetDataObject();
            if (snapshot.IsEmpty)
            {
                if (restoredData != null && restoredData.GetFormats(false).Length > 0)
                {
                    throw new ClipboardOperationException("The empty clipboard snapshot could not be restored.");
                }

                return;
            }

            if (restoredData == null)
            {
                throw new ClipboardOperationException("The restored clipboard contains no data.");
            }

            var restoredFormats = new HashSet<string>(
                restoredData.GetFormats(false),
                StringComparer.OrdinalIgnoreCase);
            string[] missingFormats = snapshot.Formats
                .Where(format => !restoredFormats.Contains(format))
                .ToArray();
            if (missingFormats.Length > 0)
            {
                throw new ClipboardOperationException(
                    "The clipboard restore omitted formats: " + string.Join(", ", missingFormats));
            }
        }

        private static bool AreClipboardTextsEquivalent(string actual, string expected)
        {
            return string.Equals(
                NormalizeClipboardText(actual),
                NormalizeClipboardText(expected),
                StringComparison.Ordinal);
        }

        private static string NormalizeClipboardText(string value)
        {
            return (value ?? string.Empty)
                .Replace("\r\n", "\n")
                .Replace("\r", "\n");
        }

        private static uint GetRequiredSequenceNumber()
        {
            uint sequenceNumber = GetClipboardSequenceNumber();
            if (sequenceNumber == 0)
            {
                throw new ClipboardOperationException(
                    "The clipboard sequence number is unavailable, so safe restoration cannot be guaranteed.");
            }

            return sequenceNumber;
        }

        private static T RunOnSta<T>(string operationName, Func<T> action)
        {
            T result = default(T);
            Exception failure = null;
            var staThread = new Thread(() =>
            {
                try
                {
                    result = action();
                }
                catch (Exception ex)
                {
                    failure = ex;
                }
            });
            staThread.IsBackground = true;
            staThread.SetApartmentState(ApartmentState.STA);
            staThread.Start();
            staThread.Join();

            if (failure != null)
            {
                var clipboardFailure = failure as ClipboardOperationException;
                if (clipboardFailure != null)
                {
                    throw clipboardFailure;
                }

                throw new ClipboardOperationException(
                    $"Failed to {operationName}.",
                    failure);
            }

            return result;
        }
    }
}
