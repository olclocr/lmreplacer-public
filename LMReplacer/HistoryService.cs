using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using Newtonsoft.Json;

namespace LMReplacer
{
    public class HistoryService
    {
        private static HistoryService _instance;
        private static readonly object _lock = new object();

        private List<HistoryItem> _history;
        private readonly string _historyFilePath;
        private readonly SemaphoreSlim _saveSemaphore = new SemaphoreSlim(1, 1);
        private bool _loadFailed;
        private string _recoveryBackupPath;
        private const int MaxHistoryCount = 50;

        public static HistoryService Instance
        {
            get
            {
                if (_instance == null)
                {
                    lock (_lock)
                    {
                        if (_instance == null)
                        {
                            _instance = new HistoryService();
                        }
                    }
                }
                return _instance;
            }
        }

        private HistoryService()
        {
            _historyFilePath = Path.Combine(SettingsService.AppFolderPath, "history.json");
            _history = LoadHistory();
        }

        public List<HistoryItem> LoadHistory()
        {
            if (!File.Exists(_historyFilePath))
            {
                ClearLoadFailure();
                return new List<HistoryItem>();
            }

            try
            {
                string json = File.ReadAllText(_historyFilePath, Encoding.UTF8);
                var loaded = JsonConvert.DeserializeObject<List<HistoryItem>>(json);
                if (loaded == null)
                {
                    throw new JsonSerializationException("History contained a null root value.");
                }

                ClearLoadFailure();
                return loaded;
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("History Load Error", ex.ToString());
                _loadFailed = true;
                _recoveryBackupPath = PreserveFailedHistoryFile(ex);
                return new List<HistoryItem>();
            }
        }

        private void SaveHistoryAsync()
        {
            Task.Run(async () =>
            {
                bool acquired = false;
                try
                {
                    await _saveSemaphore.WaitAsync();
                    acquired = true;
                    EnsureFailedLoadCanBeRecovered();

                    List<HistoryItem> copyToSave;
                    lock (_lock)
                    {
                        copyToSave = new List<HistoryItem>(_history);
                    }

                    string json = JsonConvert.SerializeObject(copyToSave, Formatting.Indented);
                    WriteAllTextAtomically(_historyFilePath, json);
                    ClearLoadFailure();
                }
                catch (Exception ex)
                {
                    LoggingService.AppendToLog("History Save Error", ex.ToString());
                }
                finally
                {
                    if (acquired)
                    {
                        _saveSemaphore.Release();
                    }
                }
            });
        }

        public List<HistoryItem> GetHistory()
        {
            lock (_lock)
            {
                return new List<HistoryItem>(_history);
            }
        }

        public void AddToHistory(HistoryItem entry, int insertAfterIndex = -1)
        {
            lock (_lock)
            {
                if (insertAfterIndex < 0 || insertAfterIndex >= _history.Count - 1)
                {
                    _history.Add(entry);
                }
                else
                {
                    _history.Insert(insertAfterIndex + 1, entry);
                }

                // Enforce maximum capacity
                while (_history.Count > MaxHistoryCount)
                {
                    _history.RemoveAt(0); // Remove oldest
                }
            }
            SaveHistoryAsync();
        }

        public void AddRange(IEnumerable<HistoryItem> entries)
        {
            lock (_lock)
            {
                _history.AddRange(entries);
                while (_history.Count > MaxHistoryCount)
                {
                    _history.RemoveAt(0);
                }
            }
            SaveHistoryAsync();
        }

        public int GetHistoryIndex(string historyItemId)
        {
            if (string.IsNullOrEmpty(historyItemId))
            {
                return -1;
            }

            lock (_lock)
            {
                return _history.FindIndex(item => string.Equals(item.Id, historyItemId, StringComparison.OrdinalIgnoreCase));
            }
        }

        public HistoryItem GetHistoryItem(string historyItemId)
        {
            if (string.IsNullOrEmpty(historyItemId))
            {
                return null;
            }

            lock (_lock)
            {
                return _history.FirstOrDefault(item => string.Equals(item.Id, historyItemId, StringComparison.OrdinalIgnoreCase));
            }
        }

        public HistoryItem UpdateHistoryItem(string historyItemId, Action<HistoryItem> updateAction)
        {
            if (string.IsNullOrEmpty(historyItemId) || updateAction == null)
            {
                return null;
            }

            HistoryItem updatedItem = null;
            lock (_lock)
            {
                updatedItem = _history.FirstOrDefault(item => string.Equals(item.Id, historyItemId, StringComparison.OrdinalIgnoreCase));
                if (updatedItem == null)
                {
                    return null;
                }

                updateAction(updatedItem);
            }

            SaveHistoryAsync();
            return updatedItem;
        }

        public void ClearHistory()
        {
            lock (_lock)
            {
                _history.Clear();
            }
            SaveHistoryAsync();
        }

        private void ClearLoadFailure()
        {
            _loadFailed = false;
            _recoveryBackupPath = null;
        }

        private string PreserveFailedHistoryFile(Exception loadError)
        {
            if (!File.Exists(_historyFilePath))
            {
                return null;
            }

            return FailedSettingsFileRecovery.Quarantine(
                _historyFilePath,
                backupPath =>
                {
                    LoggingService.AppendToLog(
                        "History Recovery",
                        "Quarantined failed history at '" +
                        backupPath +
                        "' after load error: " +
                        loadError.Message);
                },
                backupError =>
                {
                    LoggingService.AppendToLog("History Recovery Failed", backupError.ToString());
                });
        }

        private void EnsureFailedLoadCanBeRecovered()
        {
            if (!_loadFailed)
            {
                return;
            }

            FailedSettingsFileRecovery.EnsureCanReplace(
                _historyFilePath,
                _recoveryBackupPath,
                "Cannot save history because the failed source could not be quarantined safely.");
        }

        private static void WriteAllTextAtomically(string filePath, string content)
        {
            AtomicSettingsFileWriter.WriteAllText(
                filePath,
                content,
                "History directory could not be determined.",
                cleanupError =>
                {
                    LoggingService.AppendToLog("History Cleanup Error", cleanupError.ToString());
                });
        }
    }
}
