
namespace LMReplacer
{
    internal sealed class MainPanelViewState
    {
        public string AutoShortcut { get; set; }
        public string RedShortcut { get; set; }
        public string GreenShortcut { get; set; }
        public string BlueShortcut { get; set; }
        public string OcrShortcut { get; set; }
        public string SttShortcut { get; set; }
        public string StatusText { get; set; } = "Ready.";
        public string RecordButtonText { get; set; } = "Start STT";
        public bool IsPinned { get; set; } = true;
        public bool IsLayoutLocked { get; set; } = true;
        public bool CaptureEnabled { get; set; }
        public bool OcrEnabled { get; set; }
        public bool AutoEnabled { get; set; }
        public bool ManualEnabled { get; set; }
        public bool PromptSelectionEnabled { get; set; }
        public bool SettingsEnabled { get; set; }
        public bool RecordEnabled { get; set; }
        public bool PinnedToggleEnabled { get; set; }
        public bool MoveEnabled { get; set; }
        public bool CloseEnabled { get; set; }
        public bool StatusCopiesSessionLog { get; set; }
        public bool ShowAutoSelect { get; set; } = true;
        public int ManualPromptRowCount { get; set; } = MainPanelSettings.DefaultManualPromptCount;
        public bool ShowRgb { get; set; } = true;
        public bool ShowRed { get; set; } = true;
        public bool ShowGreen { get; set; } = true;
        public bool ShowBlue { get; set; } = true;
        public bool ShowOcr { get; set; } = true;
        public bool ShowStt { get; set; } = true;
        public System.Collections.Generic.List<MainPanelMenuButton> MenuButtonOrder { get; set; }
        public System.Collections.Generic.List<MainPanelDetachedButton> DetachedButtons { get; set; }
        public System.Collections.Generic.List<MainPanelButtonAppearance> ButtonAppearances { get; set; }
    }
}
