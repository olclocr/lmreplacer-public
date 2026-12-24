using System;
using System.Collections.Generic;
using System.Linq;

namespace LMReplacer
{
    public enum MainPanelMenuButton
    {
        AutoSelect = 0, ManualPrompt1 = 1, ManualPrompt2 = 2, ManualPrompt3 = 3,
        Red = 4, Green = 5, Blue = 6, Ocr = 7, Stt = 8, Settings = 9,
        ManualPrompt4 = 10, ManualPrompt5 = 11, ManualPrompt6 = 12, ManualPrompt7 = 13,
        ManualPrompt8 = 14, ManualPrompt9 = 15, ManualPrompt10 = 16
    }

    public sealed class MainPanelDetachedButton
    {
        public MainPanelMenuButton Button { get; set; } = (MainPanelMenuButton)(-1);
        public int X { get; set; }
        public int Y { get; set; }
        public int Width { get; set; }
        public int Height { get; set; }
    }

    public enum MainPanelButtonTextColor { Black, Gray, White, Red, Blue, Green }

    public sealed class MainPanelButtonAppearance
    {
        public MainPanelMenuButton Button { get; set; } = (MainPanelMenuButton)(-1);
        public bool LeftClickThrough { get; set; }
        public bool TransparentBackground { get; set; }
        public int? BackgroundArgb { get; set; }
        public MainPanelButtonTextColor? TextColor { get; set; }
    }

    public class MainPanelSettings
    {
        public const int MinimumCaptureOverlayThickness = 1;
        public const int MaximumCaptureOverlayThickness = 5;
        public const int DefaultCaptureOverlayThickness = 2;
        public const int MinimumManualPromptCount = 0;
        public const int MaximumManualPromptCount = 10;
        public const int DefaultManualPromptCount = 1;

        public MainPanelSettings() : this(initializeDefaults: true)
        {
        }

        internal MainPanelSettings(bool initializeDefaults)
        {
        }

        public string LastPromptId { get; set; }
        public string ManualPromptId { get; set; }
        public List<string> ManualPromptIds { get; set; }
        public bool CaptureOverlayRedEnabled { get; set; } = true;
        public bool CaptureOverlayGreenEnabled { get; set; } = true;
        public bool CaptureOverlayBlueEnabled { get; set; } = true;
        public bool? ShowAutoSelect { get; set; }
        public int? ManualPromptCount { get; set; }
        public bool? ShowRgb { get; set; }
        public bool? ShowRed { get; set; }
        public bool? ShowGreen { get; set; }
        public bool? ShowBlue { get; set; }
        public bool? ShowOcr { get; set; }
        public bool? ShowStt { get; set; }
        public List<MainPanelMenuButton> MenuButtonOrder { get; set; }
        public List<MainPanelDetachedButton> DetachedButtons { get; set; }
        public List<MainPanelButtonAppearance> ButtonAppearances { get; set; }
        public bool CapturePanelPinned { get; set; }
        public bool LayoutLocked { get; set; } = true;
        public int CaptureOverlayRedWidth { get; set; }
        public int CaptureOverlayRedHeight { get; set; }
        public int CaptureOverlayRedX { get; set; }
        public int CaptureOverlayRedY { get; set; }
        public int CaptureOverlayGreenWidth { get; set; }
        public int CaptureOverlayGreenHeight { get; set; }
        public int CaptureOverlayGreenX { get; set; }
        public int CaptureOverlayGreenY { get; set; }
        public int CaptureOverlayBlueWidth { get; set; }
        public int CaptureOverlayBlueHeight { get; set; }
        public int CaptureOverlayBlueX { get; set; }
        public int CaptureOverlayBlueY { get; set; }
        public int CaptureOverlayOpacityPercent { get; set; }
        public int CaptureOverlayThickness { get; set; }
        public int CaptureControlsWidth { get; set; }
        public int CaptureControlsHeight { get; set; }
        public int CaptureControlsX { get; set; }
        public int CaptureControlsY { get; set; }
        public string PinnedTargetProcessName { get; set; }
        public string PinnedTargetWindowTitle { get; set; }

        [Newtonsoft.Json.JsonProperty]
        internal PinnedControlReference PinnedTextTarget { get; set; }

        internal MainPanelSettings Copy()
        {
            var copy = (MainPanelSettings)MemberwiseClone();
            copy.ManualPromptIds = ManualPromptIds?.ToList();
            copy.MenuButtonOrder = NormalizeMenuButtonOrder(MenuButtonOrder);
            copy.DetachedButtons = NormalizeDetachedButtons(DetachedButtons);
            copy.ButtonAppearances = NormalizeButtonAppearances(ButtonAppearances);
            return copy;
        }

        public static List<MainPanelButtonAppearance> NormalizeButtonAppearances(IEnumerable<MainPanelButtonAppearance> appearances)
        {
            return (appearances ?? Enumerable.Empty<MainPanelButtonAppearance>())
                .Where(item => item != null && Enum.IsDefined(typeof(MainPanelMenuButton), item.Button))
                .GroupBy(item => item.Button).Select(group => new MainPanelButtonAppearance
                {
                    Button = group.Key,
                    LeftClickThrough = group.First().LeftClickThrough,
                    TransparentBackground = group.First().TransparentBackground,
                    BackgroundArgb = group.First().BackgroundArgb.HasValue
                        ? (int?)(group.First().BackgroundArgb.Value | unchecked((int)0xff000000)) : null,
                    TextColor = group.First().TextColor.HasValue
                        && Enum.IsDefined(typeof(MainPanelButtonTextColor), group.First().TextColor.Value)
                        ? group.First().TextColor : null
                }).ToList();
        }

        public MainPanelButtonAppearance GetButtonAppearance(MainPanelMenuButton button)
        {
            if (!Enum.IsDefined(typeof(MainPanelMenuButton), button)) throw new ArgumentOutOfRangeException(nameof(button));
            return NormalizeButtonAppearances(ButtonAppearances).FirstOrDefault(item => item.Button == button)
                ?? new MainPanelButtonAppearance { Button = button };
        }

        public void SetButtonAppearance(MainPanelButtonAppearance appearance)
        {
            if (appearance == null) throw new ArgumentNullException(nameof(appearance));
            if (!Enum.IsDefined(typeof(MainPanelMenuButton), appearance.Button)) throw new ArgumentOutOfRangeException(nameof(appearance));
            if (appearance.TextColor.HasValue && !Enum.IsDefined(typeof(MainPanelButtonTextColor), appearance.TextColor.Value))
                throw new ArgumentOutOfRangeException(nameof(appearance));
            ButtonAppearances = NormalizeButtonAppearances(new[] { appearance }
                .Concat((ButtonAppearances ?? Enumerable.Empty<MainPanelButtonAppearance>()).Where(item => item != null && item.Button != appearance.Button)));
        }

        public static List<MainPanelMenuButton> NormalizeMenuButtonOrder(IEnumerable<MainPanelMenuButton> order)
        {
            var defaults = new[] { MainPanelMenuButton.AutoSelect }
                .Concat(Enumerable.Range(0, MaximumManualPromptCount).Select(GetManualPromptButton))
                .Concat(new[] { MainPanelMenuButton.Red, MainPanelMenuButton.Green, MainPanelMenuButton.Blue,
                    MainPanelMenuButton.Ocr, MainPanelMenuButton.Stt, MainPanelMenuButton.Settings }).ToList();
            return (order ?? Enumerable.Empty<MainPanelMenuButton>()).Where(defaults.Contains)
                .Concat(defaults).Distinct().ToList();
        }

        public static List<MainPanelDetachedButton> NormalizeDetachedButtons(IEnumerable<MainPanelDetachedButton> buttons)
        {
            return (buttons ?? Enumerable.Empty<MainPanelDetachedButton>())
                .Where(item => item != null && Enum.IsDefined(typeof(MainPanelMenuButton), item.Button))
                .GroupBy(item => item.Button).Select(group => new MainPanelDetachedButton
                {
                    Button = group.Key, X = group.First().X, Y = group.First().Y,
                    Width = Math.Max(0, group.First().Width), Height = Math.Max(0, group.First().Height)
                }).ToList();
        }

        public static MainPanelMenuButton GetManualPromptButton(int index)
        {
            if (index < 0 || index >= MaximumManualPromptCount) throw new ArgumentOutOfRangeException(nameof(index));
            return index < 3 ? MainPanelMenuButton.ManualPrompt1 + index : MainPanelMenuButton.ManualPrompt4 + index - 3;
        }

        public static int GetManualPromptIndex(MainPanelMenuButton button)
        {
            if (button >= MainPanelMenuButton.ManualPrompt1 && button <= MainPanelMenuButton.ManualPrompt3)
                return (int)button - (int)MainPanelMenuButton.ManualPrompt1;
            if (button >= MainPanelMenuButton.ManualPrompt4 && button <= MainPanelMenuButton.ManualPrompt10)
                return (int)button - (int)MainPanelMenuButton.ManualPrompt4 + 3;
            return -1;
        }

        public bool IsMenuButtonVisible(MainPanelMenuButton button)
        {
            switch (button)
            {
                case MainPanelMenuButton.AutoSelect: return ResolveVisibility(ShowAutoSelect);
                case MainPanelMenuButton.Red: return IsColorButtonVisible(CaptureOverlayColor.Red);
                case MainPanelMenuButton.Green: return IsColorButtonVisible(CaptureOverlayColor.Green);
                case MainPanelMenuButton.Blue: return IsColorButtonVisible(CaptureOverlayColor.Blue);
                case MainPanelMenuButton.Ocr: return ResolveVisibility(ShowOcr);
                case MainPanelMenuButton.Stt: return ResolveVisibility(ShowStt);
                case MainPanelMenuButton.Settings: return true;
                default:
                    return GetManualPromptIndex(button) >= 0
                        && GetManualPromptIndex(button) < NormalizeManualPromptCount(ManualPromptCount);
            }
        }

        public void SetMenuButtonVisible(MainPanelMenuButton button, bool visible)
        {
            ShowRed = IsColorButtonVisible(CaptureOverlayColor.Red);
            ShowGreen = IsColorButtonVisible(CaptureOverlayColor.Green);
            ShowBlue = IsColorButtonVisible(CaptureOverlayColor.Blue);
            switch (button)
            {
                case MainPanelMenuButton.AutoSelect: ShowAutoSelect = visible; break;
                case MainPanelMenuButton.Red: ShowRed = visible; break;
                case MainPanelMenuButton.Green: ShowGreen = visible; break;
                case MainPanelMenuButton.Blue: ShowBlue = visible; break;
                case MainPanelMenuButton.Ocr: ShowOcr = visible; break;
                case MainPanelMenuButton.Stt: ShowStt = visible; break;
                case MainPanelMenuButton.Settings: return;
                default:
                    if (GetManualPromptIndex(button) < 0)
                        throw new ArgumentOutOfRangeException(nameof(button));
                    int index = GetManualPromptIndex(button);
                    int count = NormalizeManualPromptCount(ManualPromptCount);
                    if (visible && index == count) ManualPromptCount = count + 1;
                    else if (!visible && index < count)
                    {
                        var ids = NormalizeManualPromptIds(ManualPromptIds, ManualPromptId, LastPromptId, count);
                        ids.RemoveAt(index);
                        ManualPromptIds = ids;
                        ManualPromptCount = count - 1;
                        ManualPromptId = ids.FirstOrDefault() ?? string.Empty;
                        LastPromptId = ManualPromptId;
                        DetachedButtons = NormalizeDetachedButtons(DetachedButtons).Where(item => item.Button != button).ToList();
                        foreach (var item in DetachedButtons.Where(item => GetManualPromptIndex(item.Button) > index))
                            item.Button = GetManualPromptButton(GetManualPromptIndex(item.Button) - 1);
                        ButtonAppearances = NormalizeButtonAppearances(ButtonAppearances).Where(item => item.Button != button).ToList();
                        foreach (var item in ButtonAppearances.Where(item => GetManualPromptIndex(item.Button) > index))
                            item.Button = GetManualPromptButton(GetManualPromptIndex(item.Button) - 1);
                    }
                    break;
            }
            ShowRgb = IsColorButtonVisible(CaptureOverlayColor.Red) || IsColorButtonVisible(CaptureOverlayColor.Green)
                || IsColorButtonVisible(CaptureOverlayColor.Blue);
            if (!visible && GetManualPromptIndex(button) < 0)
                DetachedButtons = NormalizeDetachedButtons(DetachedButtons).Where(item => item.Button != button).ToList();
        }

        public bool IsCaptureOverlayEnabled(CaptureOverlayColor color)
        {
            return color == CaptureOverlayColor.Green ? CaptureOverlayGreenEnabled
                : color == CaptureOverlayColor.Blue ? CaptureOverlayBlueEnabled : CaptureOverlayRedEnabled;
        }

        public bool IsColorButtonVisible(CaptureOverlayColor color)
        {
            bool? visible = color == CaptureOverlayColor.Green ? ShowGreen
                : color == CaptureOverlayColor.Blue ? ShowBlue : ShowRed;
            return ResolveVisibility(visible ?? ShowRgb);
        }

        public static int NormalizeCaptureOverlayThickness(int thickness)
        {
            return Math.Max(
                MinimumCaptureOverlayThickness,
                Math.Min(MaximumCaptureOverlayThickness, thickness));
        }

        public static int NormalizeManualPromptCount(int? count)
        {
            return Math.Max(
                MinimumManualPromptCount,
                Math.Min(MaximumManualPromptCount, count ?? DefaultManualPromptCount));
        }

        public static bool ResolveVisibility(bool? value)
        {
            return value ?? true;
        }

        public static List<string> NormalizeManualPromptIds(
            IEnumerable<string> promptIds,
            string primaryPromptId,
            string lastPromptId,
            int manualPromptCount)
        {
            int count = NormalizeManualPromptCount(manualPromptCount);
            string fallbackPromptId = FirstNonEmpty(primaryPromptId, lastPromptId);
            List<string> normalized = (promptIds ?? Enumerable.Empty<string>())
                .Select(promptId => (promptId ?? string.Empty).Trim())
                .Take(MaximumManualPromptCount)
                .ToList();

            while (normalized.Count < count)
            {
                normalized.Add(fallbackPromptId);
            }

            if (normalized.Count > count)
            {
                normalized.RemoveRange(count, normalized.Count - count);
            }

            return normalized;
        }

        internal bool TrySelectManualPrompt(int promptIndex, string promptId)
        {
            int count = NormalizeManualPromptCount(ManualPromptCount);
            if (promptIndex < 0 || promptIndex >= count)
            {
                return false;
            }

            NormalizeManualPromptSelection();
            string selectedId = string.IsNullOrWhiteSpace(promptId) ? string.Empty : promptId;
            ManualPromptIds[promptIndex] = selectedId;
            SetPrimaryManualPromptId(selectedId);
            return true;
        }

        internal void NormalizeManualPromptSelection()
        {
            int count = NormalizeManualPromptCount(ManualPromptCount);
            ManualPromptCount = count;
            ManualPromptIds = NormalizeManualPromptIds(ManualPromptIds, ManualPromptId, LastPromptId, count);
        }

        internal List<string> GetManualPromptSelection()
        {
            NormalizeManualPromptSelection();
            return new List<string>(ManualPromptIds);
        }

        internal bool SynchronizeManualPromptSelection(IEnumerable<string> selectedPromptIds)
        {
            List<string> effectiveIds = NormalizeManualPromptIds(
                selectedPromptIds, ManualPromptId, LastPromptId, NormalizeManualPromptCount(ManualPromptCount));
            if ((ManualPromptIds ?? Enumerable.Empty<string>())
                .Select(id => id ?? string.Empty)
                .SequenceEqual(effectiveIds, StringComparer.OrdinalIgnoreCase))
            {
                return false;
            }

            ManualPromptIds = effectiveIds;
            SetPrimaryManualPromptId(effectiveIds.FirstOrDefault(id => !string.IsNullOrWhiteSpace(id)));
            return true;
        }

        private void SetPrimaryManualPromptId(string promptId)
        {
            if (!string.IsNullOrWhiteSpace(promptId))
            {
                ManualPromptId = promptId;
                LastPromptId = promptId;
            }
        }

        private static string FirstNonEmpty(params string[] values)
        {
            foreach (string value in values ?? new string[0])
            {
                if (!string.IsNullOrWhiteSpace(value))
                {
                    return value.Trim();
                }
            }

            return string.Empty;
        }
    }

    public enum CaptureOverlayColor
    {
        Red,
        Green,
        Blue
    }

    internal static class CaptureOverlayColorCatalog
    {
        public static readonly CaptureOverlayColor[] All =
        {
            CaptureOverlayColor.Red,
            CaptureOverlayColor.Green,
            CaptureOverlayColor.Blue
        };

        public static string GetParameterName(CaptureOverlayColor color)
        {
            switch (color)
            {
                case CaptureOverlayColor.Green:
                    return "green";
                case CaptureOverlayColor.Blue:
                    return "blue";
                default:
                    return "red";
            }
        }

        public static string GetDisplayName(CaptureOverlayColor color)
        {
            switch (color)
            {
                case CaptureOverlayColor.Green:
                    return "Green";
                case CaptureOverlayColor.Blue:
                    return "Blue";
                default:
                    return "Red";
            }
        }

        public static string GetButtonText(CaptureOverlayColor color)
        {
            switch (color)
            {
                case CaptureOverlayColor.Green:
                    return "G";
                case CaptureOverlayColor.Blue:
                    return "B";
                default:
                    return "R";
            }
        }

        public static System.Drawing.Color GetButtonTextColor(CaptureOverlayColor color)
        {
            return color == CaptureOverlayColor.Green ? System.Drawing.Color.Green
                : color == CaptureOverlayColor.Blue ? System.Drawing.Color.Blue : System.Drawing.Color.Red;
        }

        public static System.Drawing.Color GetColor(CaptureOverlayColor color)
        {
            switch (color)
            {
                case CaptureOverlayColor.Green:
                    return System.Drawing.Color.LimeGreen;
                case CaptureOverlayColor.Blue:
                    return System.Drawing.Color.DodgerBlue;
                default:
                    return System.Drawing.Color.Red;
            }
        }
    }
}
