using System;
using System.IO;
using System.IO.Pipes;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LMReplacer
{
    internal static class Program
    {
        internal const string GuestUserId = "guest";
        internal const string StartupLaunchArgument = "--startup";

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(IntPtr hWnd);

        [DllImport("user32.dll")]
        private static extern bool ShowWindow(IntPtr hWnd, int nCmdShow);

        private const int SW_RESTORE = 9;

        private static Mutex _appMutex;
        private const string MutexName = @"Global\LMReplacer_SingleInstance_Mutex_20260409";

        [STAThread]
        private static void Main(string[] args)
        {
            if (args.Length == 1 && args[0] == PinnedControlTextService.WorkerArgument)
            {
                PinnedControlTextWorker.Run();
                return;
            }

            _appMutex = new Mutex(true, MutexName, out bool createdNew);

            string protocolArg = args.FirstOrDefault(a => a.StartsWith("lmreplacer://", StringComparison.OrdinalIgnoreCase));
            bool isStartupLaunch = args.Any(IsStartupLaunchArgument);

            if (!createdNew)
            {
                var currentProcess = System.Diagnostics.Process.GetCurrentProcess();
                var runningProcess = System.Diagnostics.Process.GetProcessesByName(currentProcess.ProcessName)
                    .FirstOrDefault(p => p.Id != currentProcess.Id);

                if (runningProcess != null && !isStartupLaunch)
                {
                    string ipcMessage = string.IsNullOrEmpty(protocolArg)
                        ? IpcServer.ShowMainPanelMessage
                        : protocolArg;

                    try
                    {
                        using (var client = new NamedPipeClientStream(".", "LMReplacer_IPC_Pipe", PipeDirection.Out))
                        {
                            client.Connect(3000);
                            using (var writer = new StreamWriter(client, Encoding.UTF8))
                            {
                                writer.Write(ipcMessage);
                                writer.Flush();
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        LoggingService.AppendToLog("IPC Client Error", ex.Message);
                    }

                    IntPtr hWnd = runningProcess.MainWindowHandle;
                    if (hWnd != IntPtr.Zero)
                    {
                        ShowWindow(hWnd, SW_RESTORE);
                        SetForegroundWindow(hWnd);
                    }
                }

                return;
            }

            try
            {
                RunApp(protocolArg, isStartupLaunch);
            }
            finally
            {
                if (_appMutex != null)
                {
                    try { _appMutex.ReleaseMutex(); } catch { }
                    _appMutex.Dispose();
                }
            }
        }

        private static void RunApp(string protocolArg, bool isStartupLaunch)
        {
            RegisterProtocol();
            MigrateAutoRunCommand();

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);

            Application.Run(new StartupApplicationContext(protocolArg, isStartupLaunch));
        }

        internal static bool IsStartupLaunchArgument(string value)
        {
            return string.Equals(value, StartupLaunchArgument, StringComparison.OrdinalIgnoreCase);
        }

        internal static string BuildStartupLaunchCommand()
        {
            return "\"" + Application.ExecutablePath + "\" " + StartupLaunchArgument;
        }

        internal static bool IsCurrentAutoRunCommand(string value)
        {
            string command = (value ?? string.Empty).Trim();
            return string.Equals(command, BuildStartupLaunchCommand(), StringComparison.OrdinalIgnoreCase)
                || string.Equals(command, Application.ExecutablePath, StringComparison.OrdinalIgnoreCase)
                || string.Equals(command.Trim('"'), Application.ExecutablePath, StringComparison.OrdinalIgnoreCase);
        }

        private static void MigrateAutoRunCommand()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", true))
                {
                    if (key == null)
                    {
                        return;
                    }

                    object value = key.GetValue("LMReplacer");
                    string currentValue = value == null ? string.Empty : value.ToString();
                    string desiredValue = BuildStartupLaunchCommand();
                    if (IsCurrentAutoRunCommand(currentValue) &&
                        !string.Equals(currentValue.Trim(), desiredValue, StringComparison.OrdinalIgnoreCase))
                    {
                        key.SetValue("LMReplacer", desiredValue);
                    }
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("AutoRun Migration Error", ex.Message);
            }
        }

        private sealed class StartupApplicationContext : ApplicationContext
        {
            private readonly string _protocolArg;
            private readonly bool _isStartupLaunch;
            private SplashForm _splash;

            public StartupApplicationContext(string protocolArg, bool isStartupLaunch)
            {
                _protocolArg = protocolArg;
                _isStartupLaunch = isStartupLaunch;
                Application.Idle += InitializeOnIdle;
            }

            private async void InitializeOnIdle(object sender, EventArgs e)
            {
                Application.Idle -= InitializeOnIdle;
                await InitializeAsync();
            }

            private async Task InitializeAsync()
            {
                try
                {
                    ServerSettings settings = SettingsService.Instance.LoadServerSettings();
                    string startupUserId = EnsureStartupUserId(settings);
                    ApplicationVersionInfo.LogCurrentBuildVersion();

                    _splash = new SplashForm(startupUserId, autoClose: true);
                    _splash.Show();

                    await RefreshStartupDefaultSettingsAsync(settings.PromptHubUrl);

                    var form1 = new Form1(
                        startupUserId,
                        showStartupSplash: false,
                        showMainPanelOnLoad: !_isStartupLaunch);
                    if (!string.IsNullOrEmpty(_protocolArg))
                    {
                        form1.SetInitialProtocolArg(_protocolArg);
                    }

                    form1.FormClosed += (formSender, formArgs) => ExitThread();
                    MainForm = form1;
                    form1.Show();
                }
                catch (Exception ex)
                {
                    LoggingService.AppendToLog("Startup Initialization Error", ex.ToString());
                    DiagnosticMessageBox.Show(
                        "프로그램 시작 중 오류가 발생했습니다.\n" + ex.Message,
                        "Startup Error",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Error, exception: ex);
                    ExitThread();
                }
            }

            private static async Task RefreshStartupDefaultSettingsAsync(string promptHubUrl)
            {
                try
                {
                    await DefaultSettingsProvider.Instance.LoadAsync(new DefaultSettingsLoadOptions
                    {
                        PreferredHubUrl = promptHubUrl,
                        BypassCache = true
                    });
                }
                catch (Exception ex)
                {
                    LoggingService.AppendToLog("Startup Default Settings Refresh Error", ex.ToString());
                }
            }
        }

        internal static string EnsureStartupUserId(ServerSettings settings)
        {
            if (settings == null)
            {
                return GuestUserId;
            }

            string currentUserId = NormalizeUserId(settings.UserId);
            if (!ShouldPromptForUserId(currentUserId))
            {
                SaveStartupUserIdIfChanged(settings, currentUserId);
                return currentUserId;
            }

            string selectedUserId = GuestUserId;
            using (var dialog = new UserIdInputDialog())
            {
                if (dialog.ShowDialog() == DialogResult.OK)
                {
                    selectedUserId = NormalizeUserId(dialog.UserId);
                }
            }

            SaveStartupUserIdIfChanged(settings, selectedUserId);
            return selectedUserId;
        }

        internal static bool ShouldPromptForUserId(string userId)
        {
            return string.IsNullOrWhiteSpace(userId) || IsGuestUserId(userId);
        }

        internal static string NormalizeUserId(string userId)
        {
            string trimmed = (userId ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(trimmed) || IsGuestUserId(trimmed))
            {
                return GuestUserId;
            }

            return trimmed;
        }

        internal static bool IsGuestUserId(string userId)
        {
            return string.Equals((userId ?? string.Empty).Trim(), GuestUserId, StringComparison.OrdinalIgnoreCase);
        }

        private static void SaveStartupUserIdIfChanged(ServerSettings settings, string userId)
        {
            string normalizedUserId = NormalizeUserId(userId);
            if (string.Equals(settings.UserId ?? string.Empty, normalizedUserId, StringComparison.Ordinal))
            {
                return;
            }

            try
            {
                settings.UserId = normalizedUserId;
                SettingsService.Instance.SaveServerSettings(settings);
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Startup User ID Save Error", ex.ToString());
            }
        }

        private static void RegisterProtocol()
        {
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.CreateSubKey(@"Software\Classes\lmreplacer"))
                {
                    key.SetValue("", "URL:LMReplacer Protocol");
                    key.SetValue("URL Protocol", "");
                    using (var shellKey = key.CreateSubKey(@"shell\open\command"))
                    {
                        shellKey.SetValue("", $"\"{Application.ExecutablePath}\" \"%1\"");
                    }
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Program Protocol Register Error", ex.Message);
            }
        }
    }
}