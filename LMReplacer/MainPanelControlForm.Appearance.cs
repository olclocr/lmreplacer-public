using System;
using System.Drawing;
using System.Linq;
using System.Threading.Tasks;
using System.Windows.Forms;

namespace LMReplacer
{
    internal sealed partial class MainPanelControlForm
    {
        private ScreenColorPickerForm _colorPicker;

        private void AddButtonSettingsMenuItems()
        {
            var source = _detachedMenus.FirstOrDefault(pair => pair.Value == _menuContextAnchor);
            if (source.Value == null) return;
            MainPanelMenuButton button = source.Key;
            MainPanelButtonAppearance appearance = _menuSettings.GetButtonAppearance(button);
            var settings = new ToolStripMenuItem("버튼 설정");
            var leftClick = new ToolStripMenuItem("좌클릭");
            foreach (bool enabled in new[] { true, false })
            {
                var item = new ToolStripMenuItem(enabled ? "통과" : "차단 (기본)")
                {
                    Checked = appearance.LeftClickThrough == enabled
                };
                item.Click += (s, e) => RunUiActionAsync(() =>
                {
                    _coordinator.SetLeftClickThrough(button, enabled);
                    return Task.CompletedTask;
                });
                leftClick.DropDownItems.Add(item);
            }
            settings.DropDownItems.Add(leftClick);
            var background = new ToolStripMenuItem("배경색");
            var transparent = new ToolStripMenuItem("투명") { Checked = appearance.TransparentBackground };
            transparent.Click += (s, e) => RunUiActionAsync(() =>
            {
                var updated = _menuSettings.GetButtonAppearance(button);
                updated.TransparentBackground = true;
                _coordinator.SetMenuButtonAppearance(updated);
                return Task.CompletedTask;
            });
            var eyedropper = new ToolStripMenuItem("스포이트 (화면에서 색 추출)…") { Checked = !appearance.TransparentBackground };
            eyedropper.Click += (s, e) => RunUiActionAsync(() => PickButtonBackgroundAsync(button));
            background.DropDownItems.Add(transparent);
            background.DropDownItems.Add(eyedropper);
            settings.DropDownItems.Add(background);

            var foreground = new ToolStripMenuItem("글자색");
            foreach (MainPanelButtonTextColor color in Enum.GetValues(typeof(MainPanelButtonTextColor)))
            {
                string label = GetMenuTextColorLabel(color);
                var item = new ToolStripMenuItem(label)
                {
                    Checked = GetMenuTextColor(button, appearance.TextColor).ToArgb() == GetMenuTextColor(button, color).ToArgb()
                };
                item.Click += (s, e) => RunUiActionAsync(() =>
                {
                    var updated = _menuSettings.GetButtonAppearance(button);
                    updated.TextColor = color;
                    _coordinator.SetMenuButtonAppearance(updated);
                    return Task.CompletedTask;
                });
                foreground.DropDownItems.Add(item);
            }
            settings.DropDownItems.Add(foreground);
            _menuContext.Items.Add(settings);
        }

        private async Task PickButtonBackgroundAsync(MainPanelMenuButton button)
        {
            _menuContext.Close();
            if (_colorPicker != null || !_detachedMenus.TryGetValue(button, out FloatingMenuForm target)) return;
            using (var picker = new ScreenColorPickerForm())
            {
                _colorPicker = picker;
                try
                {
                    Color? color = await picker.SelectAsync(this);
                    if (!color.HasValue || IsDisposed || !Visible || target.IsDisposed
                        || !_detachedMenus.TryGetValue(button, out FloatingMenuForm current) || current != target) return;
                    var appearance = _menuSettings.GetButtonAppearance(button);
                    appearance.TransparentBackground = false;
                    appearance.BackgroundArgb = color.Value.ToArgb();
                    _coordinator.SetMenuButtonAppearance(appearance);
                }
                finally { _colorPicker = null; }
            }
        }

        private static string GetMenuTextColorLabel(MainPanelButtonTextColor color)
        {
            switch (color)
            {
                case MainPanelButtonTextColor.Black: return "검정";
                case MainPanelButtonTextColor.Gray: return "회색";
                case MainPanelButtonTextColor.White: return "흰색";
                case MainPanelButtonTextColor.Red: return "빨강";
                case MainPanelButtonTextColor.Blue: return "파랑";
                case MainPanelButtonTextColor.Green: return "초록";
                default: throw new ArgumentOutOfRangeException(nameof(color));
            }
        }

        private static Color GetMenuTextColor(MainPanelMenuButton button, MainPanelButtonTextColor? selected)
        {
            if (selected.HasValue)
            {
                switch (selected.Value)
                {
                    case MainPanelButtonTextColor.Black: return Color.Black;
                    case MainPanelButtonTextColor.Gray: return Color.Gray;
                    case MainPanelButtonTextColor.White: return Color.White;
                    case MainPanelButtonTextColor.Red: return Color.Red;
                    case MainPanelButtonTextColor.Blue: return Color.Blue;
                    case MainPanelButtonTextColor.Green: return Color.Green;
                    default: throw new ArgumentOutOfRangeException(nameof(selected));
                }
            }
            // Older settings keep the RGB action labels until a text color is chosen.
            switch (button)
            {
                case MainPanelMenuButton.Red: return CaptureOverlayColorCatalog.GetButtonTextColor(CaptureOverlayColor.Red);
                case MainPanelMenuButton.Green: return CaptureOverlayColorCatalog.GetButtonTextColor(CaptureOverlayColor.Green);
                case MainPanelMenuButton.Blue: return CaptureOverlayColorCatalog.GetButtonTextColor(CaptureOverlayColor.Blue);
                default: return Color.Black;
            }
        }

        private void ApplyMenuAppearance()
        {
            foreach (var pair in _detachedMenus)
            {
                var appearance = _menuSettings.GetButtonAppearance(pair.Key);
                Color background = appearance.BackgroundArgb.HasValue ? Color.FromArgb(appearance.BackgroundArgb.Value) : SurfaceColor;
                Color foreground = GetMenuTextColor(pair.Key, appearance.TextColor);
                SetMenuControlColors(pair.Value, background, foreground);
                pair.Value.SetTransparentBackground(appearance.TransparentBackground);
            }
        }

        private static void SetMenuControlColors(Control control, Color background, Color foreground)
        {
            control.BackColor = background;
            control.ForeColor = foreground;
            if (control is FixedBorderButton button)
            {
                button.PressedBackColor = background;
                button.FlatAppearance.BorderSize = 0;
            }
            foreach (Control child in control.Controls) SetMenuControlColors(child, background, foreground);
        }

        private sealed partial class FloatingMenuForm
        {
            private readonly MainPanelTransparentButtonSurface _transparentSurface;
            private bool _transparentBackground;

            public void SetTransparentBackground(bool enabled)
            {
                if (_transparentBackground == enabled) return;
                _transparentBackground = enabled;
                _transparentSurface.Enabled = enabled;
                if (IsHandleCreated) RecreateHandle();
                _transparentSurface.Refresh();
            }

            protected override void Dispose(bool disposing)
            {
                if (disposing)
                {
                    ShortcutTips.Dispose();
                    _transparentSurface.Dispose();
                }
                base.Dispose(disposing);
            }
        }
    }
}
