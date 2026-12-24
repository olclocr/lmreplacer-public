﻿﻿﻿﻿using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;

namespace LMReplacer
{
    public sealed class HotkeyRegistrationFailure
    {
        public HotkeyRegistrationFailure(string displayName, Keys key, uint modifiers, string errorMessage)
        {
            DisplayName = displayName ?? string.Empty;
            Key = key;
            Modifiers = modifiers;
            ErrorMessage = errorMessage ?? string.Empty;
        }

        public string DisplayName { get; private set; }
        public Keys Key { get; private set; }
        public uint Modifiers { get; private set; }
        public string ErrorMessage { get; private set; }
    }

    public sealed class HotkeyRegistrationResult
    {
        private readonly List<HotkeyRegistrationFailure> _failures = new List<HotkeyRegistrationFailure>();

        public int AttemptedCount { get; private set; }
        public int RegisteredCount { get; private set; }
        public IList<HotkeyRegistrationFailure> Failures
        {
            get { return _failures.AsReadOnly(); }
        }
        public bool HasFailures
        {
            get { return _failures.Count > 0; }
        }

        internal void RecordSuccess()
        {
            AttemptedCount++;
            RegisteredCount++;
        }

        internal void RecordFailure(HotkeyRegistrationFailure failure)
        {
            AttemptedCount++;
            _failures.Add(failure);
        }
    }

    public class HotkeyManager : IDisposable
    {
        private readonly IntPtr _hWnd;
        private readonly List<GlobalHotkey> _hotkeys = new List<GlobalHotkey>();
        private readonly Dictionary<int, PromptItem> _idToPromptMap = new Dictionary<int, PromptItem>();
        private readonly Dictionary<int, List<CaptureOverlayColor>> _idToOcrColorMap = new Dictionary<int, List<CaptureOverlayColor>>();

        public const int HOTKEY_ID_STT = 8999;
        public const int HOTKEY_ID_AUTORUN = 9000;
        public const int HOTKEY_ID_OCR_RED = 9001;
        public const int HOTKEY_ID_OCR_GREEN = 9002;
        public const int HOTKEY_ID_OCR_BLUE = 9003;
        public const int HOTKEY_ID_OCR_ROI = 9004;
        public const int HOTKEY_ID_PROMPT_START = 10000;

        public HotkeyManager(IntPtr hWnd)
        {
            _hWnd = hWnd;
        }

        public void UnregisterAll()
        {
            foreach (var hotkey in _hotkeys)
            {
                hotkey.Dispose();
            }
            _hotkeys.Clear();
            _idToPromptMap.Clear();
            _idToOcrColorMap.Clear();
        }

        public HotkeyRegistrationResult RegisterAll(ServerSettings settings, List<PromptItem> prompts)
        {
            if (settings == null)
            {
                throw new ArgumentNullException(nameof(settings));
            }

            UnregisterAll();
            HotkeyRegistrationResult result = new HotkeyRegistrationResult();

            TryRegister(result, "STT 호출", HOTKEY_ID_STT, settings.SttModifiers, settings.SttHotkey);
            TryRegister(result, "자동선택", HOTKEY_ID_AUTORUN, settings.AutoRunModifiers, settings.AutoRunHotkey);
            TryRegister(result, OcrPromptRouting.RoiKeyword, HOTKEY_ID_OCR_ROI, settings.OcrRoiModifiers, settings.OcrRoiHotkey);
            RegisterOcrHotkeys(result, settings);

            List<PromptItem> promptItems = prompts ?? new List<PromptItem>();
            for (int i = 0; i < promptItems.Count; i++)
            {
                var prompt = promptItems[i];
                if (prompt.Hotkey == Keys.None) continue;

                int hotkeyId = HOTKEY_ID_PROMPT_START + i;
                TryRegister(
                    result,
                    $"프롬프트 '{prompt.Title}'",
                    hotkeyId,
                    prompt.HotkeyModifiers,
                    prompt.Hotkey,
                    prompt);
            }

            return result;
        }

        private void RegisterOcrHotkeys(HotkeyRegistrationResult result, ServerSettings settings)
        {
            var definitions = new[]
            {
                new OcrHotkeyDefinition(OcrPromptRouting.RedKeyword, HOTKEY_ID_OCR_RED, CaptureOverlayColor.Red, settings.OcrRedModifiers, settings.OcrRedHotkey),
                new OcrHotkeyDefinition(OcrPromptRouting.GreenKeyword, HOTKEY_ID_OCR_GREEN, CaptureOverlayColor.Green, settings.OcrGreenModifiers, settings.OcrGreenHotkey),
                new OcrHotkeyDefinition(OcrPromptRouting.BlueKeyword, HOTKEY_ID_OCR_BLUE, CaptureOverlayColor.Blue, settings.OcrBlueModifiers, settings.OcrBlueHotkey)
            };

            Dictionary<string, int> registeredGestureIds = new Dictionary<string, int>(StringComparer.Ordinal);
            foreach (OcrHotkeyDefinition definition in definitions)
            {
                if (definition.Key == Keys.None)
                {
                    continue;
                }

                string gestureKey = ((int)definition.Modifiers).ToString() + ":" + ((int)definition.Key).ToString();
                int existingHotkeyId;
                if (registeredGestureIds.TryGetValue(gestureKey, out existingHotkeyId))
                {
                    _idToOcrColorMap[existingHotkeyId].Add(definition.Color);
                    result.RecordSuccess();
                    continue;
                }

                if (TryRegister(result, definition.DisplayName, definition.HotkeyId, definition.Modifiers, definition.Key))
                {
                    registeredGestureIds[gestureKey] = definition.HotkeyId;
                    _idToOcrColorMap[definition.HotkeyId] = new List<CaptureOverlayColor> { definition.Color };
                }
            }
        }

        private bool TryRegister(
            HotkeyRegistrationResult result,
            string displayName,
            int hotkeyId,
            uint modifiers,
            Keys key,
            PromptItem prompt = null)
        {
            if (key == Keys.None)
            {
                return false;
            }

            try
            {
                var hotkey = new GlobalHotkey(_hWnd, hotkeyId, modifiers, key);
                _hotkeys.Add(hotkey);
                if (prompt != null)
                {
                    _idToPromptMap.Add(hotkeyId, prompt);
                }

                result.RecordSuccess();
                return true;
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog($"Hotkey Registration Error ({displayName})", ex.Message);
                result.RecordFailure(new HotkeyRegistrationFailure(displayName, key, modifiers, ex.Message));
                return false;
            }
        }

        public PromptItem GetPromptById(int id)
        {
            if (_idToPromptMap.TryGetValue(id, out var prompt))
            {
                return prompt;
            }
            return null;
        }

        public IList<CaptureOverlayColor> GetOcrColorsById(int id)
        {
            List<CaptureOverlayColor> colors;
            if (_idToOcrColorMap.TryGetValue(id, out colors))
            {
                return colors.AsReadOnly();
            }

            return new CaptureOverlayColor[0];
        }

        private sealed class OcrHotkeyDefinition
        {
            public OcrHotkeyDefinition(string displayName, int hotkeyId, CaptureOverlayColor color, uint modifiers, Keys key)
            {
                DisplayName = displayName;
                HotkeyId = hotkeyId;
                Color = color;
                Modifiers = modifiers;
                Key = key;
            }

            public string DisplayName { get; private set; }
            public int HotkeyId { get; private set; }
            public CaptureOverlayColor Color { get; private set; }
            public uint Modifiers { get; private set; }
            public Keys Key { get; private set; }
        }

        public void Dispose()
        {
            UnregisterAll();
        }
    }
}
