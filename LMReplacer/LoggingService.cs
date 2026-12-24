﻿﻿﻿using System;
using System.Collections.Concurrent;
using System.IO;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace LMReplacer
{
    public static class LoggingService
    {
        private static readonly ConcurrentQueue<string> _logQueue = new ConcurrentQueue<string>();
        private static readonly SemaphoreSlim _signal = new SemaphoreSlim(0);
        private static readonly object _stateLock = new object();
        private static bool _isProcessing = false;
        private static CancellationTokenSource _cts;
        private static Task _loggerTask;

        /// <summary>
        
        /// </summary>
        public static void StartLogger()
        {
            lock (_stateLock)
            {
                if (_isProcessing && _loggerTask != null && !_loggerTask.IsCompleted)
                {
                    return;
                }

                _isProcessing = true;
                _cts = new CancellationTokenSource();
                CancellationToken token = _cts.Token;
                _loggerTask = Task.Run(() => ProcessQueueAsync(token), token);
                _loggerTask.ContinueWith(
                    task => Console.WriteLine("Logging Service Task Error: " + task.Exception),
                    CancellationToken.None,
                    TaskContinuationOptions.OnlyOnFaulted,
                    TaskScheduler.Default);
            }
        }

        /// <summary>
        
        /// </summary>
        public static void StopLogger()
        {
            lock (_stateLock)
            {
                _isProcessing = false;
                _cts?.Cancel();
            }
        }

        public static void AppendToLog(string title, string details = "")
        {
            
            
            try {
                var settings = SettingsService.Instance.LoadServerSettings();
                if (settings != null && !settings.LogPayloads) return;
            } catch (Exception ex) { Console.WriteLine($"Logger Setting Read Error: {ex.Message}"); }

            string logEntry = $"--- {DateTime.Now:yyyy-MM-dd HH:mm:ss} --- [ {title} ] ---\n{details}\n------------------------------\n\n";
            _logQueue.Enqueue(logEntry);
            _signal.Release();
        }

        private static async Task ProcessQueueAsync(CancellationToken token)
        {
            while (!token.IsCancellationRequested)
            {
                try
                {
                    await _signal.WaitAsync(token);
                    while (_logQueue.TryDequeue(out string logEntry))
                    {
                        string logPath = SettingsService.LogFilePath;
                        string directory = Path.GetDirectoryName(logPath);
                        if (!Directory.Exists(directory))
                        {
                            Directory.CreateDirectory(directory);
                        }

                        
                        using (StreamWriter writer = new StreamWriter(logPath, true, Encoding.UTF8))
                        {
                            await writer.WriteLineAsync(logEntry);
                        }
                    }
                }
                catch (OperationCanceledException) when (token.IsCancellationRequested)
                {
                    break;
                }
                catch (Exception ex)
                {
                    
                    Console.WriteLine($"Logging Service Internal Error: {ex.Message}");
                    try
                    {
                        await Task.Delay(1000, token);
                    }
                    catch (OperationCanceledException) when (token.IsCancellationRequested)
                    {
                        break;
                    }
                }
            }
        }
    }
}
