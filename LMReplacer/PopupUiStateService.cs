using System.IO;
using System.Text;
using Newtonsoft.Json;
using System;

namespace LMReplacer
{
    public class PopupUiStateService
    {
        private static readonly PopupUiStateService _instance = new PopupUiStateService();
        public static PopupUiStateService Instance => _instance;

        public static string StateFilePath { get; } = Path.Combine(SettingsService.AppFolderPath, "axis1_ui_state.json");
        private static readonly PopupZOrderMode[] ZOrderCycle =
        {
            PopupZOrderMode.TopOnce,
            PopupZOrderMode.AlwaysOnTop,
            PopupZOrderMode.BehindActive,
            PopupZOrderMode.AlwaysOff
        };

        private PopupUiState _cachedState;

        private PopupUiStateService()
        {
        }

        public PopupUiState Load()
        {
            if (_cachedState != null)
            {
                return _cachedState;
            }

            if (!File.Exists(StateFilePath))
            {
                _cachedState = CreateDefaultState();
                Save(_cachedState);
                return _cachedState;
            }

            try
            {
                string json = File.ReadAllText(StateFilePath, Encoding.UTF8);
                _cachedState = JsonConvert.DeserializeObject<PopupUiState>(json) ?? new PopupUiState();
            }
            catch
            {
                _cachedState = CreateDefaultState();
            }

            return _cachedState;
        }

        private static PopupUiState CreateDefaultState()
        {
            try
            {
                var result = DefaultSettingsProvider.Instance.GetLastResultOrLocal();
                return DefaultSettingsProvider.Instance.CreatePopupUiState(result.Bundle);
            }
            catch (Exception ex)
            {
                Console.WriteLine("[Popup UI Defaults Error] " + ex.Message);
                return new PopupUiState();
            }
        }

        public void Save(PopupUiState state)
        {
            var savedState = state ?? new PopupUiState();
            string json = JsonConvert.SerializeObject(savedState, Formatting.Indented);
            SettingsService.WriteAllTextAtomically(StateFilePath, json);
            _cachedState = savedState;
        }

        public void SetShowMarkdown(bool showMarkdown)
        {
            var state = Load();
            if (state.ShowMarkdown == showMarkdown) return;
            Save(new PopupUiState
            {
                ZOrderMode = state.ZOrderMode,
                PopupLocationX = state.PopupLocationX,
                PopupLocationY = state.PopupLocationY,
                ShowMarkdown = showMarkdown
            });
        }

        public PopupZOrderMode GetZOrderMode()
        {
            return Load().ZOrderMode;
        }

        public void SetZOrderMode(PopupZOrderMode mode)
        {
            var state = Load();
            if (state.ZOrderMode == mode)
            {
                return;
            }

            state.ZOrderMode = mode;
            Save(state);
        }

        public void CycleZOrderMode()
        {
            var state = Load();
            int currentIndex = Array.IndexOf(ZOrderCycle, state.ZOrderMode);
            if (currentIndex < 0)
            {
                currentIndex = Array.IndexOf(ZOrderCycle, PopupZOrderMode.BehindActive);
            }

            state.ZOrderMode = ZOrderCycle[(currentIndex + 1) % ZOrderCycle.Length];
            Save(state);
        }

        public void SavePopupLocation(int x, int y)
        {
            var state = Load();
            state.PopupLocationX = x;
            state.PopupLocationY = y;
            Save(state);
        }
    }
}
