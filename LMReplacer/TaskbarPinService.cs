using System;
using System.IO;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using System.Windows.Forms;

namespace LMReplacer
{
    internal sealed class TaskbarPinResult
    {
        private TaskbarPinResult(bool success, bool alreadyInDesiredState, string message)
        {
            Success = success;
            AlreadyInDesiredState = alreadyInDesiredState;
            Message = message;
        }

        public bool Success { get; private set; }
        public bool AlreadyInDesiredState { get; private set; }
        public string Message { get; private set; }

        public static TaskbarPinResult Done(string message)
        {
            return new TaskbarPinResult(true, false, message);
        }

        public static TaskbarPinResult Already(string message)
        {
            return new TaskbarPinResult(true, true, message);
        }

        public static TaskbarPinResult Failed(string message)
        {
            return new TaskbarPinResult(false, false, message);
        }
    }

    internal static class TaskbarPinService
    {
        private const string TaskbarPinnedFolder =
            @"Microsoft\Internet Explorer\Quick Launch\User Pinned\TaskBar";

        public static bool IsCurrentExecutablePinned()
        {
            return IsExecutablePinned(Application.ExecutablePath);
        }

        public static TaskbarPinResult PinCurrentExecutable()
        {
            return SetCurrentExecutablePinState(true);
        }

        public static TaskbarPinResult UnpinCurrentExecutable()
        {
            return SetCurrentExecutablePinState(false);
        }

        private static TaskbarPinResult SetCurrentExecutablePinState(bool shouldPin)
        {
            string executablePath = Application.ExecutablePath;
            if (string.IsNullOrWhiteSpace(executablePath) || !File.Exists(executablePath))
            {
                return TaskbarPinResult.Failed("LMReplacer executable was not found.");
            }

            bool isPinned = IsExecutablePinned(executablePath);
            if (isPinned == shouldPin)
            {
                return TaskbarPinResult.Already(
                    shouldPin
                        ? "LMReplacer is already pinned to the taskbar."
                        : "LMReplacer is already unpinned from the taskbar.");
            }

            if (!InvokeTaskbarVerb(executablePath, shouldPin))
            {
                return TaskbarPinResult.Failed(
                    "Windows did not expose the taskbar pin shell verb.");
            }

            Thread.Sleep(700);
            bool updatedPinnedState = IsExecutablePinned(executablePath);
            if (updatedPinnedState != shouldPin)
            {
                return TaskbarPinResult.Failed(
                    "Taskbar pin state could not be verified after the shell command.");
            }

            return TaskbarPinResult.Done(
                shouldPin
                    ? "LMReplacer was pinned to the taskbar."
                    : "LMReplacer was unpinned from the taskbar.");
        }

        private static bool IsExecutablePinned(string executablePath)
        {
            try
            {
                string pinnedDirectory = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
                    TaskbarPinnedFolder);
                if (!Directory.Exists(pinnedDirectory))
                {
                    return false;
                }

                string normalizedExecutablePath = NormalizePath(executablePath);
                foreach (string shortcutPath in Directory.GetFiles(pinnedDirectory, "*.lnk"))
                {
                    string shortcutTarget;
                    if (TryGetShortcutTarget(shortcutPath, out shortcutTarget) &&
                        string.Equals(
                            NormalizePath(shortcutTarget),
                            normalizedExecutablePath,
                            StringComparison.OrdinalIgnoreCase))
                    {
                        return true;
                    }
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Taskbar Pin State Error", ex.ToString());
            }

            return false;
        }

        private static bool TryGetShortcutTarget(string shortcutPath, out string targetPath)
        {
            targetPath = null;
            object shell = null;
            object shortcut = null;
            try
            {
                Type shellType = Type.GetTypeFromProgID("WScript.Shell");
                if (shellType == null)
                {
                    return false;
                }

                shell = Activator.CreateInstance(shellType);
                shortcut = shellType.InvokeMember(
                    "CreateShortcut",
                    BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { shortcutPath });
                if (shortcut == null)
                {
                    return false;
                }

                object target = shortcut.GetType().InvokeMember(
                    "TargetPath",
                    BindingFlags.GetProperty,
                    null,
                    shortcut,
                    null);
                targetPath = target as string;
                return !string.IsNullOrWhiteSpace(targetPath);
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Taskbar Shortcut Read Error", ex.ToString());
                return false;
            }
            finally
            {
                ReleaseComObject(shortcut);
                ReleaseComObject(shell);
            }
        }

        private static bool InvokeTaskbarVerb(string executablePath, bool shouldPin)
        {
            object shell = null;
            object folder = null;
            object folderItem = null;
            object verbs = null;
            try
            {
                Type shellType = Type.GetTypeFromProgID("Shell.Application");
                if (shellType == null)
                {
                    return false;
                }

                shell = Activator.CreateInstance(shellType);
                folder = shellType.InvokeMember(
                    "Namespace",
                    BindingFlags.InvokeMethod,
                    null,
                    shell,
                    new object[] { Path.GetDirectoryName(executablePath) });
                if (folder == null)
                {
                    return false;
                }

                folderItem = folder.GetType().InvokeMember(
                    "ParseName",
                    BindingFlags.InvokeMethod,
                    null,
                    folder,
                    new object[] { Path.GetFileName(executablePath) });
                if (folderItem == null)
                {
                    return false;
                }

                verbs = folderItem.GetType().InvokeMember(
                    "Verbs",
                    BindingFlags.InvokeMethod,
                    null,
                    folderItem,
                    null);
                if (verbs == null)
                {
                    return false;
                }

                int verbCount = Convert.ToInt32(verbs.GetType().InvokeMember(
                    "Count",
                    BindingFlags.GetProperty,
                    null,
                    verbs,
                    null));
                for (int i = 0; i < verbCount; i++)
                {
                    object verb = null;
                    try
                    {
                        verb = verbs.GetType().InvokeMember(
                            "Item",
                            BindingFlags.InvokeMethod,
                            null,
                            verbs,
                            new object[] { i });
                        string name = Convert.ToString(verb.GetType().InvokeMember(
                            "Name",
                            BindingFlags.GetProperty,
                            null,
                            verb,
                            null));
                        if (!IsTaskbarVerb(name, shouldPin))
                        {
                            continue;
                        }

                        verb.GetType().InvokeMember(
                            "DoIt",
                            BindingFlags.InvokeMethod,
                            null,
                            verb,
                            null);
                        return true;
                    }
                    finally
                    {
                        ReleaseComObject(verb);
                    }
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Taskbar Pin Verb Error", ex.ToString());
            }
            finally
            {
                ReleaseComObject(verbs);
                ReleaseComObject(folderItem);
                ReleaseComObject(folder);
                ReleaseComObject(shell);
            }

            return false;
        }

        private static bool IsTaskbarVerb(string rawVerbName, bool shouldPin)
        {
            string normalized = NormalizeVerbName(rawVerbName);
            if (string.IsNullOrEmpty(normalized))
            {
                return false;
            }

            bool mentionsTaskbar =
                normalized.Contains("taskbar") ||
                normalized.Contains("\uC791\uC5C5\uD45C\uC2DC\uC904");
            bool mentionsPin =
                normalized.Contains("pin") ||
                normalized.Contains("\uACE0\uC815");
            bool mentionsUnpin =
                normalized.Contains("unpin") ||
                normalized.Contains("\uD574\uC81C") ||
                normalized.Contains("\uC81C\uAC70");

            return shouldPin
                ? mentionsTaskbar && mentionsPin && !mentionsUnpin
                : mentionsTaskbar && mentionsUnpin;
        }

        private static string NormalizeVerbName(string rawVerbName)
        {
            if (string.IsNullOrWhiteSpace(rawVerbName))
            {
                return string.Empty;
            }

            return rawVerbName
                .Replace("&", string.Empty)
                .Replace(" ", string.Empty)
                .Replace(".", string.Empty)
                .ToLowerInvariant();
        }

        private static string NormalizePath(string path)
        {
            if (string.IsNullOrWhiteSpace(path))
            {
                return string.Empty;
            }

            try
            {
                return Path.GetFullPath(path.Trim()).TrimEnd(
                    Path.DirectorySeparatorChar,
                    Path.AltDirectorySeparatorChar);
            }
            catch
            {
                return path.Trim();
            }
        }

        private static void ReleaseComObject(object value)
        {
            if (value != null && Marshal.IsComObject(value))
            {
                Marshal.FinalReleaseComObject(value);
            }
        }
    }
}
