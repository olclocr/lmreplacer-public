using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Runtime.InteropServices;
using System.Windows.Forms;

namespace LMReplacer
{
    internal sealed partial class MainPanelControlForm
    {
        private const int MenuGripWidth = 18;
        private const int MinimumButtonHeight = 24; // 22px content plus border.
        private readonly Dictionary<MainPanelMenuButton, MenuEntry> _menuEntries = new Dictionary<MainPanelMenuButton, MenuEntry>();
        private readonly Dictionary<MainPanelMenuButton, FloatingMenuForm> _detachedMenus = new Dictionary<MainPanelMenuButton, FloatingMenuForm>();
        private readonly Panel _menuStorage = new Panel { Visible = false };
        private readonly ContextMenuStrip _menuContext = new ContextMenuStrip();
        private TransientMenuInput _contextOutsideInput;
        private readonly Timer _menuDragTimer = new Timer { Interval = 25 };
        private MainPanelSettings _menuSettings = new MainPanelSettings();
        private List<MainPanelMenuButton> _menuOrder = MainPanelSettings.NormalizeMenuButtonOrder(null);
        private string _menuLayoutKey;
        private bool _menuLayoutDirty;
        private MenuEntry _dragEntry;
        private FloatingMenuForm _dragWindow;
        private Point _dragStart;
        private Rectangle _dragOrigin;
        private readonly Dictionary<Form, Rectangle> _dragOrigins = new Dictionary<Form, Rectangle>();
        private Form _menuContextAnchor;
        private bool _dragMoved;
        public event EventHandler MenuWindowsChanged;

        [DllImport("user32.dll")]
        private static extern short GetAsyncKeyState(int key);

        private sealed class MenuEntry
        {
            public MainPanelMenuButton Id;
            public Panel Host;
            public Button Grip;
        }

        private void InitializeMenuLayout()
        {
            Controls.Add(_menuStorage);
            AddMenuEntry(MainPanelMenuButton.AutoSelect, _btnAuto);
            for (int index = 0; index < _promptRowPanels.Count; index++)
                AddMenuEntry(MainPanelSettings.GetManualPromptButton(index), _promptRowPanels[index]);
            AddMenuEntry(MainPanelMenuButton.Red, _btnOcrRed);
            AddMenuEntry(MainPanelMenuButton.Green, _btnOcrGreen);
            AddMenuEntry(MainPanelMenuButton.Blue, _btnOcrBlue);
            AddMenuEntry(MainPanelMenuButton.Ocr, _btnOcr);
            AddMenuEntry(MainPanelMenuButton.Stt, _btnRecord);
            AddMenuEntry(MainPanelMenuButton.Settings, _btnSettings);
            _menuContext.Opening += (s, e) =>
            {
                _menuContextAnchor = _menuContext.SourceControl?.FindForm() ?? this;
                BuildMenuContext();
            };
            _menuContext.Opened += (s, e) => WatchMenuContextInput();
            _menuContext.Closed += (s, e) => StopWatchingMenuContextInput();
            SetMenuContextRecursive(this);
            _menuDragTimer.Tick += (s, e) =>
            {
                if (_dragEntry != null && ((GetAsyncKeyState(0x1B) & 0x8000) != 0 || _coordinator.IsLayoutLocked))
                    CancelMenuDrag();
            };
            VisibleChanged += (s, e) =>
            {
                if (!Visible)
                {
                    _colorPicker?.Close();
                    _menuContext.Close();
                    CancelMenuDrag();
                }
                else if (_menuLayoutDirty) RebuildMenuLayout();
            };
        }

        private void AddMenuEntry(MainPanelMenuButton id, Control content)
        {
            var host = new Panel { Dock = DockStyle.Fill, Margin = Padding.Empty, Padding = Padding.Empty, BackColor = SurfaceColor };
            var grip = new MenuMoveButton
            {
                Text = MoveIcon, Cursor = Cursors.SizeAll, Dock = DockStyle.Right, Width = MenuGripWidth,
                Font = _symbolIconFont, FlatStyle = FlatStyle.Flat, BackColor = SurfaceColor, TabStop = false,
                AccessibleName = MenuButtonName(id) + " 이동"
            };
            grip.FlatAppearance.BorderSize = 0;
            content.Dock = DockStyle.Fill;
            host.Controls.Add(content);
            host.Controls.Add(grip);
            var entry = new MenuEntry { Id = id, Host = host, Grip = grip };
            _menuEntries.Add(id, entry);
            grip.MouseDown += (s, e) => BeginMenuDrag(entry, e);
            grip.MouseMove += (s, e) => MoveMenuDrag(grip.PointToScreen(e.Location));
            grip.MouseUp += (s, e) => { if (e.Button == MouseButtons.Left) EndMenuDrag(grip.PointToScreen(e.Location)); };
            grip.MouseCaptureChanged += (s, e) => { if (!grip.Capture && _dragEntry == entry) CancelMenuDrag(); };
            _menuStorage.Controls.Add(host);
            ConfigureMenuClickThrough(id, content);
            if (content is Button actionButton)
            {
                actionButton.MouseHover += (s, e) =>
                {
                    if (actionButton.FindForm() is FloatingMenuForm window) ShowHoverHint(window.ShortcutTips, actionButton);
                };
                actionButton.MouseLeave += (s, e) =>
                {
                    if (actionButton.FindForm() is FloatingMenuForm window) window.ShortcutTips.Hide(actionButton);
                };
            }
        }

        private void ConfigureMenuClickThrough(MainPanelMenuButton id, Control control)
        {
            if (control is FixedBorderButton button)
            {
                button.BeforeLeftMouseClick = point =>
                {
                    if (!_menuSettings.GetButtonAppearance(id).LeftClickThrough || !button.Enabled || IsResizeHit(button, point)
                        || (button is PromptDropDownButton selector && !selector.CanRelayClick)) return;
                    RunUiActionAsync(() =>
                    {
                        bool completed = WindowManager.ForwardLeftClickWithoutActivation(button.PointToScreen(point));
                        string relayStatus = completed ? string.Empty : "좌클릭을 보냈지만 처리 완료는 확인하지 못했습니다. 자동 재시도하지 않습니다.";
                        if (!completed)
                        {
                            _lblStatus.Text = relayStatus;
                            LoggingService.AppendToLog("Main Panel Click Completion Unconfirmed", relayStatus);
                        }
                        return System.Threading.Tasks.Task.CompletedTask;
                    });
                };
            }
            foreach (Control child in control.Controls) ConfigureMenuClickThrough(id, child);
        }

        private void SetMenuContextRecursive(Control control)
        {
            control.ContextMenuStrip = _menuContext;
            foreach (Control child in control.Controls) SetMenuContextRecursive(child);
        }

        private static string MenuButtonName(MainPanelMenuButton id)
        {
            switch (id)
            {
                case MainPanelMenuButton.AutoSelect: return "Auto Select";
                case MainPanelMenuButton.Red: return "Red";
                case MainPanelMenuButton.Green: return "Green";
                case MainPanelMenuButton.Blue: return "Blue";
                case MainPanelMenuButton.Ocr: return "OCR";
                case MainPanelMenuButton.Stt: return "STT";
                case MainPanelMenuButton.Settings: return "Setting";
                default: return "수동 프롬프트 " + (MainPanelSettings.GetManualPromptIndex(id) + 1);
            }
        }

        private void WatchMenuContextInput()
        {
            try
            {
                _contextOutsideInput = new TransientMenuInput(_menuContext,
                    (point, leftDown) => ContainsMenuPoint(_menuContext, point), _menuContext.Close);
            }
            catch (System.ComponentModel.Win32Exception ex)
            {
                _menuContext.Close();
                LoggingService.AppendToLog("Main Panel Context Menu Input Failed", ex.ToString());
            }
        }

        private void StopWatchingMenuContextInput()
        {
            _contextOutsideInput?.Dispose();
            _contextOutsideInput = null;
        }

        private static bool ContainsMenuPoint(ToolStripDropDown menu, Point point)
        {
            if (!menu.Visible) return false;
            if (menu.Bounds.Contains(point)) return true;
            return menu.Items.OfType<ToolStripDropDownItem>()
                .Any(item => item.HasDropDownItems && ContainsMenuPoint(item.DropDown, point));
        }

        private void BuildMenuContext()
        {
            foreach (ToolStripItem item in _menuContext.Items.Cast<ToolStripItem>().ToArray()) item.Dispose();
            _menuContext.Items.Clear();
            var add = new ToolStripMenuItem("버튼 추가");
            var remove = new ToolStripMenuItem("버튼 제거");
            foreach (MainPanelMenuButton id in MainPanelSettings.NormalizeMenuButtonOrder(null))
            {
                if (id == MainPanelMenuButton.Settings) continue;
                bool visible = _menuSettings.IsMenuButtonVisible(id);
                int manualIndex = MainPanelSettings.GetManualPromptIndex(id);
                if (!visible && manualIndex >= 0
                    && manualIndex != MainPanelSettings.NormalizeManualPromptCount(_menuSettings.ManualPromptCount)) continue;
                var item = new ToolStripMenuItem(MenuButtonName(id));
                item.Click += (s, e) => RunUiActionAsync(() =>
                {
                    _coordinator.SetMenuButtonVisible(id, !visible, visible ? null : GetAddedMenuPlacement(id));
                    return System.Threading.Tasks.Task.CompletedTask;
                });
                (visible ? remove : add).DropDownItems.Add(item);
            }
            add.Enabled = add.DropDownItems.Count > 0;
            remove.Enabled = remove.DropDownItems.Count > 0;
            _menuContext.Items.Add(add);
            _menuContext.Items.Add(remove);
            AddButtonSettingsMenuItems();
            foreach (var pair in _detachedMenus)
            {
                if (pair.Value != _menuContextAnchor) continue;
                int promptIndex = MainPanelSettings.GetManualPromptIndex(pair.Key);
                if (promptIndex < 0) break;
                var selector = _promptSelectors[promptIndex];
                var select = new ToolStripMenuItem("프롬프트 선택") { Enabled = selector.CanSelectPrompt };
                select.Click += (s, e) => RunUiActionAsync(() =>
                {
                    _menuContext.Close();
                    selector.ShowPromptSelection();
                    return System.Threading.Tasks.Task.CompletedTask;
                });
                bool canEdit = Guid.TryParse(GetSelectedPromptId(promptIndex), out Guid promptId) && promptId != Guid.Empty;
                var edit = new ToolStripMenuItem("프롬프트 편집") { Enabled = canEdit };
                edit.Click += (s, e) => RunUiActionAsync(() =>
                {
                    _coordinator.EditPrompt(promptId);
                    return System.Threading.Tasks.Task.CompletedTask;
                });
                _menuContext.Items.Add(new ToolStripSeparator());
                _menuContext.Items.Add(select);
                _menuContext.Items.Add(edit);
                break;
            }
        }

        private void ApplyMenuViewState(MainPanelViewState state)
        {
            var settings = new MainPanelSettings
            {
                LayoutLocked = state.IsLayoutLocked,
                ShowAutoSelect = state.ShowAutoSelect, ManualPromptCount = state.ManualPromptRowCount,
                ShowRed = state.ShowRgb && state.ShowRed, ShowGreen = state.ShowRgb && state.ShowGreen,
                ShowBlue = state.ShowRgb && state.ShowBlue, ShowOcr = state.ShowOcr, ShowStt = state.ShowStt,
                MenuButtonOrder = MainPanelSettings.NormalizeMenuButtonOrder(state.MenuButtonOrder),
                DetachedButtons = MainPanelSettings.NormalizeDetachedButtons(state.DetachedButtons),
                ButtonAppearances = MainPanelSettings.NormalizeButtonAppearances(state.ButtonAppearances)
            };
            string key = settings.LayoutLocked + ":" + string.Join(",", settings.MenuButtonOrder.Select(id => (int)id))
                + ":" + string.Join(",", settings.MenuButtonOrder.Select(id => settings.IsMenuButtonVisible(id)))
                + ":" + string.Join(",", settings.DetachedButtons.Select(item => item.Button + "/" + item.X + "/" + item.Y + "/" + item.Width + "/" + item.Height));
            _menuSettings = settings;
            if (key == _menuLayoutKey) return;
            CancelMenuDrag();
            _menuLayoutKey = key;
            _menuLayoutDirty = true;
            _menuOrder = settings.MenuButtonOrder;
            RebuildMenuLayout();
        }

        private void RebuildMenuLayout()
        {
            if (!Visible) return;
            foreach (var id in _detachedMenus.Keys.Where(id => !_menuSettings.IsMenuButtonVisible(id)).ToArray())
            {
                _menuStorage.Controls.Add(_menuEntries[id].Host);
                _detachedMenus[id].Dispose();
                _detachedMenus.Remove(id);
            }
            var saved = _menuSettings.DetachedButtons.ToDictionary(item => item.Button);
            Point next = new Point(Left, Bottom);
            foreach (var id in _menuOrder.Where(_menuSettings.IsMenuButtonVisible))
            {
                FloatingMenuForm window;
                bool created = !_detachedMenus.TryGetValue(id, out window);
                if (created)
                {
                    window = new FloatingMenuForm(this) { Text = MenuButtonName(id), ContextMenuStrip = _menuContext };
                    _detachedMenus.Add(id, window);
                    window.Controls.Add(_menuEntries[id].Host);
                    RegisterResizeTarget(window);
                }
                MainPanelDetachedButton item;
                if (saved.TryGetValue(id, out item))
                {
                    Size size = new Size(item.Width > 0 ? item.Width : Math.Max(MinimumPanelWidth, Width),
                        item.Height > 0 ? item.Height : ButtonRowHeight + 2);
                    window.Bounds = ConstrainRestoredMenuBounds(new Point(item.X, item.Y), size);
                }
                else if (created)
                {
                    window.Bounds = ConstrainRestoredMenuBounds(next, new Size(Width, ButtonRowHeight + 2));
                }
                _menuEntries[id].Grip.Visible = !_menuSettings.LayoutLocked;
                _menuEntries[id].Host.Visible = true;
                next = new Point(window.Left, window.Bottom);
            }
            _menuLayoutDirty = false;
            LayoutRunRows();
            ApplyShortcutHints();
            ApplyMenuAppearance();
            MenuWindowsChanged?.Invoke(this, EventArgs.Empty);
        }

        public List<MainPanelMenuButton> GetMenuButtonOrderByPosition()
        {
            CancelMenuDrag();
            var visible = _menuOrder.Where(_detachedMenus.ContainsKey).ToList();
            var queue = new Queue<MainPanelMenuButton>(visible.OrderBy(id => _detachedMenus[id].Top).ThenBy(id => _detachedMenus[id].Left));
            return _menuOrder.Select(id => visible.Contains(id) ? queue.Dequeue() : id).ToList();
        }

        public List<MainPanelDetachedButton> GetMenuButtonGeometry()
        {
            var geometry = MainPanelSettings.NormalizeDetachedButtons(_menuSettings.DetachedButtons).ToDictionary(item => item.Button);
            foreach (var pair in _detachedMenus)
                geometry[pair.Key] = new MainPanelDetachedButton
                {
                    Button = pair.Key, X = pair.Value.Left, Y = pair.Value.Top,
                    Width = pair.Value.Width, Height = pair.Value.Height
                };
            return geometry.Values.ToList();
        }

        private static Rectangle ConstrainRestoredMenuBounds(Point point, Size size)
        {
            Rectangle area = Screen.FromPoint(point).WorkingArea;
            size = new Size(Math.Max(MinimumPanelWidth, Math.Min(size.Width, area.Width)),
                Math.Max(MinimumButtonHeight, Math.Min(size.Height, area.Height)));
            return new Rectangle(ConstrainMenuLocation(point, size), size);
        }

        private static Point ConstrainMenuLocation(Point point, Size size)
        {
            Rectangle area = Screen.FromPoint(point).WorkingArea;
            return MainPanelMenuGeometry.ConstrainLocation(point, size, area);
        }

        public IEnumerable<Form> GetDetachedMenuForms()
        {
            return _detachedMenus.Values.Cast<Form>().ToArray();
        }

        public IEnumerable<Form> GetMenuForms()
        {
            return GetDetachedMenuForms();
        }

        private List<Form> GetMenuChain(Form root)
        {
            var chain = new List<Form> { root };
            for (int index = 0; index < chain.Count; index++)
            {
                Form upper = chain[index];
                chain.AddRange(GetDetachedMenuForms().Where(form => form.Visible && !chain.Contains(form)
                    && form.Left == upper.Left && form.Top == upper.Bottom));
            }
            return chain;
        }

        private MainPanelDetachedButton GetAddedMenuPlacement(MainPanelMenuButton button)
        {
            Form anchor = _menuContextAnchor ?? this;
            if (anchor.IsDisposed || (anchor != this && !_detachedMenus.Values.Contains(anchor))) anchor = this;
            Form bottom = GetMenuChain(anchor).OrderByDescending(form => form.Bottom).First();
            Rectangle bounds = ConstrainRestoredMenuBounds(new Point(bottom.Left, bottom.Bottom),
                new Size(bottom.Width, bottom == this ? ButtonRowHeight + 2 : bottom.Height));
            return new MainPanelDetachedButton { Button = button, X = bounds.X, Y = bounds.Y,
                Width = bounds.Width, Height = bounds.Height };
        }

        private void BeginMenuDrag(MenuEntry entry, MouseEventArgs e)
        {
            if (e.Button == MouseButtons.Right) { CancelMenuDrag(); return; }
            if (_coordinator.IsLayoutLocked || e.Button != MouseButtons.Left || !_detachedMenus.ContainsKey(entry.Id)) return;
            if (IsResizeHit(entry.Grip, e.Location)) return;
            CancelMenuDrag();
            _dragEntry = entry;
            _dragWindow = _detachedMenus[entry.Id];
            _dragStart = entry.Grip.PointToScreen(e.Location);
            _dragOrigin = _dragWindow.Bounds;
            foreach (Form window in GetMenuChain(_dragWindow))
                _dragOrigins.Add(window, window.Bounds);
            entry.Grip.Capture = true;
            _menuDragTimer.Start();
        }

        private void MoveMenuDrag(Point point)
        {
            if (_dragEntry == null) return;
            var threshold = new Rectangle(_dragStart.X - SystemInformation.DragSize.Width / 2,
                _dragStart.Y - SystemInformation.DragSize.Height / 2, SystemInformation.DragSize.Width, SystemInformation.DragSize.Height);
            if (!_dragMoved && threshold.Contains(point)) return;
            _dragMoved = true;
            Rectangle desired = new Rectangle(new Point(_dragOrigin.X + point.X - _dragStart.X,
                _dragOrigin.Y + point.Y - _dragStart.Y), _dragOrigin.Size);
            Rectangle snapped = GetMagneticBounds(_dragWindow, desired);
            Rectangle group = snapped;
            foreach (var pair in _dragOrigins.Where(pair => pair.Key != _dragWindow))
                group = Rectangle.Union(group, GetFollowingBounds(pair.Value, snapped));
            Rectangle area = Screen.FromRectangle(snapped).WorkingArea;
            if (group.Width <= area.Width && group.Height <= area.Height)
                snapped.Offset(Math.Max(area.Left - group.Left, Math.Min(0, area.Right - group.Right)),
                    Math.Max(area.Top - group.Top, Math.Min(0, area.Bottom - group.Bottom)));
            _dragWindow.Bounds = snapped;
            foreach (var pair in _dragOrigins.Where(pair => pair.Key != _dragWindow))
                pair.Key.Bounds = GetFollowingBounds(pair.Value, snapped);
        }

        private Rectangle GetFollowingBounds(Rectangle origin, Rectangle root)
        {
            return MainPanelMenuGeometry.FollowBelow(origin, _dragOrigin, root);
        }

        private Rectangle GetMagneticBounds(Form lower, Rectangle desired)
        {
            Rectangle? header = Visible && !_dragOrigins.ContainsKey(this) ? Bounds : (Rectangle?)null;
            return MainPanelMenuGeometry.SnapBelow(desired, header,
                GetDetachedMenuForms().Where(form => form != lower && form.Visible && !_dragOrigins.ContainsKey(form))
                    .Select(form => form.Bounds), bounds => Screen.FromRectangle(bounds).WorkingArea);
        }

        private void EndMenuDrag(Point point)
        {
            if (_dragEntry == null) return;
            if (!_dragMoved || _coordinator.IsLayoutLocked || (GetAsyncKeyState(0x1B) & 0x8000) != 0)
            {
                CancelMenuDrag();
                return;
            }
            MoveMenuDrag(point);
            var origins = new Dictionary<Form, Rectangle>(_dragOrigins);
            var geometry = GetMenuButtonGeometry();
            FinishMenuDrag(false);
            RunUiActionAsync(() =>
            {
                SaveMenuPositions(origins, geometry);
                return System.Threading.Tasks.Task.CompletedTask;
            });
        }

        private void SaveMenuPosition(Form window, Rectangle origin, List<MainPanelDetachedButton> geometry)
        {
            SaveMenuPositions(new Dictionary<Form, Rectangle> { [window] = origin }, geometry);
        }

        private void SaveMenuPositions(Dictionary<Form, Rectangle> origins, List<MainPanelDetachedButton> geometry)
        {
            try { _coordinator.UpdateMenuLayout(_menuOrder.ToList(), geometry); }
            catch
            {
                RestoreMenuBounds(origins);
                throw;
            }
        }

        private void CancelMenuDrag() { FinishMenuDrag(true); }

        private void FinishMenuDrag(bool restore)
        {
            var entry = _dragEntry;
            _dragEntry = null;
            _dragWindow = null;
            _dragMoved = false;
            _menuDragTimer.Stop();
            if (entry != null) entry.Grip.Capture = false;
            if (restore) RestoreMenuBounds(_dragOrigins);
            _dragOrigins.Clear();
        }

        private static void RestoreMenuBounds(Dictionary<Form, Rectangle> origins)
        {
            foreach (var pair in origins)
                if (!pair.Key.IsDisposed) pair.Key.Bounds = pair.Value;
        }

        private void DisposeMenuLayout()
        {
            _colorPicker?.Dispose();
            CancelMenuDrag();
            _menuDragTimer.Dispose();
            foreach (var form in _detachedMenus.Values) form.Dispose();
            _detachedMenus.Clear();
            StopWatchingMenuContextInput();
            _menuContext.Dispose();
        }

        private sealed class MenuMoveButton : FixedBorderButton
        {
            protected override void WndProc(ref System.Windows.Forms.Message m)
            {
                if (m.Msg == WindowManager.WM_MOUSEACTIVATE) { m.Result = (IntPtr)WindowManager.MA_NOACTIVATE; return; }
                base.WndProc(ref m);
            }
        }

        private sealed partial class FloatingMenuForm : Form
        {
            public ToolTip ShortcutTips = CreateShortcutToolTip();
            private readonly MainPanelControlForm _panel;
            private Rectangle _resizeOrigin;
            public FloatingMenuForm(MainPanelControlForm panel)
            {
                _panel = panel;
                AutoScaleMode = AutoScaleMode.None;
                FormBorderStyle = FormBorderStyle.None;
                ShowInTaskbar = false;
                StartPosition = FormStartPosition.Manual;
                BackColor = SurfaceColor;
                Padding = Padding.Empty;
                MinimumSize = new Size(MinimumPanelWidth, MinimumButtonHeight);
                _transparentSurface = new MainPanelTransparentButtonSurface(this,
                    error => _panel.RunUiActionAsync(() => System.Threading.Tasks.Task.FromException(error)));
            }
            protected override void OnHandleCreated(EventArgs e)
            {
                base.OnHandleCreated(e);
                // A ToolTip keeps native owner/tool handles. Rebind after transparency
                // changes or other handle recreation instead of retaining stale handles.
                ShortcutTips.Dispose();
                ShortcutTips = CreateShortcutToolTip();
                _panel.ApplyShortcutHints();
            }
            protected override void OnResizeBegin(EventArgs e)
            {
                _resizeOrigin = Bounds;
                base.OnResizeBegin(e);
            }
            protected override void OnResizeEnd(EventArgs e)
            {
                base.OnResizeEnd(e);
                if (_panel._coordinator.IsLayoutLocked) { Bounds = _resizeOrigin; return; }
                if (Bounds == _resizeOrigin) return;
                _panel.RunUiActionAsync(() =>
                {
                    _panel.SaveMenuPosition(this, _resizeOrigin, _panel.GetMenuButtonGeometry());
                    return System.Threading.Tasks.Task.CompletedTask;
                });
            }
            protected override bool ShowWithoutActivation { get { return true; } }
            protected override CreateParams CreateParams
            {
                get
                {
                    var result = base.CreateParams;
                    result.ExStyle |= WindowManager.WS_EX_TOOLWINDOW | WindowManager.WS_EX_NOACTIVATE;
                    if (_transparentBackground) result.ExStyle |= 0x00080000; // WS_EX_LAYERED
                    return result;
                }
            }
            protected override void WndProc(ref System.Windows.Forms.Message m)
            {
                if (m.Msg == WindowManager.WM_MOUSEACTIVATE) { m.Result = (IntPtr)WindowManager.MA_NOACTIVATE; return; }
                base.WndProc(ref m);
                if (m.Msg == WindowManager.WM_NCHITTEST && !_panel._coordinator.IsLayoutLocked && (int)m.Result == WindowManager.HTCLIENT)
                    m.Result = (IntPtr)BorderlessResizeHitTester.GetResizeHit(ClientSize, PointToClient(Cursor.Position), ResizeGripThickness);
            }
        }
    }
}
