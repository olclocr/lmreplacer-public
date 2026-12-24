namespace LMReplacer
{
    public enum PopupZOrderMode
    {
        AlwaysOnTop = 0,
        BehindActive = 1,
        AlwaysOff = 2,
        TopOnce = 3
    }

    public class PopupUiState
    {
        public PopupZOrderMode ZOrderMode { get; set; } = PopupZOrderMode.BehindActive;
        public int? PopupLocationX { get; set; }
        public int? PopupLocationY { get; set; }
        public bool ShowMarkdown { get; set; }
    }
}
