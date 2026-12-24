using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace LMReplacer
{
    internal sealed class PromptDropDownPopupForm : Form
    {
        private const int PopupBorderThickness = 1;
        private const int PopupGap = 1;
        private const int ItemsPerPage = 7;
        private const int PopupMinWidth = 120;
        private const int PopupItemHeight = 20;
        private const int PopupItemLeftPadding = 5;
        private const int PopupItemRightPadding = 6;
        private const int PopupHorizontalInset = 27;
        private const int PageButtonWidth = 20;
        private const int PageButtonHeight = 16;
        private const int PageButtonGap = 4;

        private static readonly Color PopupSurfaceColor = Color.White;
        private static readonly Color PopupSelectedColor = Color.FromArgb(228, 228, 228);
        private static readonly Color PopupPressedColor = Color.FromArgb(240, 240, 240);

        private readonly List<MainPanelPromptSelectionItem> _items;
        private readonly Action<MainPanelPromptSelectionItem> _selectionCallback;
        private readonly Font _itemFont;
        private readonly Font _pageFont;
        private readonly string _selectedId;

        private TransientMenuInput _outsideInput;
        private int _currentPage;
        private int _popupWidth;
        private int _popupHeight;

        public PromptDropDownPopupForm(IEnumerable<MainPanelPromptSelectionItem> items, string selectedId, Font baseFont, Action<MainPanelPromptSelectionItem> selectionCallback)
        {
            _items = (items ?? Enumerable.Empty<MainPanelPromptSelectionItem>()).Where(item => item != null).ToList();
            _selectionCallback = selectionCallback ?? throw new ArgumentNullException(nameof(selectionCallback));
            _selectedId = selectedId ?? string.Empty;

            float itemFontSize = Math.Max(6f, baseFont.Size - 0.25f);
            float pageFontSize = Math.Max(6f, baseFont.Size - 2.25f);
            _itemFont = new Font(baseFont.FontFamily, itemFontSize, FontStyle.Regular, GraphicsUnit.Point);
            _pageFont = new Font(baseFont.FontFamily, pageFontSize, FontStyle.Regular, GraphicsUnit.Point);

            int selectedIndex = _items.FindIndex(item => string.Equals(item.Id, selectedId, StringComparison.OrdinalIgnoreCase));
            _currentPage = selectedIndex < 0 ? 0 : selectedIndex / ItemsPerPage;

            AutoScaleMode = AutoScaleMode.None;
            BackColor = Color.Black;
            DoubleBuffered = true;
            FormBorderStyle = FormBorderStyle.None;
            Padding = new Padding(PopupBorderThickness);
            ShowInTaskbar = false;
            StartPosition = FormStartPosition.Manual;
            Text = "Prompt Selection";
        }

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams createParams = base.CreateParams;
                createParams.ExStyle |= WindowManager.WS_EX_TOOLWINDOW | WindowManager.WS_EX_NOACTIVATE;
                return createParams;
            }
        }

        protected override bool ShowWithoutActivation
        {
            get { return true; }
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                _outsideInput?.Dispose();
                _itemFont.Dispose();
                _pageFont.Dispose();
            }

            base.Dispose(disposing);
        }

        protected override void WndProc(ref System.Windows.Forms.Message m)
        {
            if (m.Msg == WindowManager.WM_MOUSEACTIVATE)
            {
                m.Result = (IntPtr)WindowManager.MA_NOACTIVATE;
                return;
            }

            base.WndProc(ref m);
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible)
            {
                _outsideInput?.Dispose();
                _outsideInput = null;
            }
            base.OnVisibleChanged(e);
        }

        public void ShowFor(PromptDropDownButton owner)
        {
            if (owner == null)
            {
                throw new ArgumentNullException(nameof(owner));
            }

            Form ownerForm = owner.FindForm();
            if (ownerForm != null && !ownerForm.IsDisposed)
            {
                _popupWidth = Math.Max(PopupMinWidth, ownerForm.Bounds.Width - (PopupHorizontalInset * 2));
            }
            else
            {
                _popupWidth = Math.Max(Math.Max(owner.Width, PopupMinWidth), MeasurePopupWidth());
            }

            _popupHeight = CalculatePopupHeight();
            ClientSize = new Size(_popupWidth, _popupHeight);
            RenderPage();

            Rectangle bounds = CalculatePopupBounds(owner);
            Bounds = bounds;

            if (ownerForm != null && !ownerForm.IsDisposed)
            {
                Show(ownerForm);
                if (IsHandleCreated)
                {
                    if (ownerForm.IsHandleCreated)
                    {
                        WindowManager.TryMoveWindowToMatchDesktop(Handle, ownerForm.Handle);
                    }

                    WindowManager.SetTopmost(Handle);
                }
            }
            else
            {
                Show();
                if (IsHandleCreated) WindowManager.SetTopmost(Handle);
            }

            _outsideInput = new TransientMenuInput(this,
                (point, leftDown) => Bounds.Contains(point), Close, watchEscape: true);
        }

        private void RenderPage()
        {
            SuspendLayout();
            Controls.Clear();

            int contentWidth = Math.Max(0, ClientSize.Width - Padding.Horizontal);
            int y = Padding.Top;
            int startIndex = _currentPage * ItemsPerPage;
            int visibleCount = Math.Min(ItemsPerPage, Math.Max(0, _items.Count - startIndex));
            int rowCount = GetPageCount() > 1 ? ItemsPerPage : Math.Max(1, visibleCount);

            for (int offset = 0; offset < rowCount; offset++)
            {
                Control rowControl;
                if (offset < visibleCount)
                {
                    MainPanelPromptSelectionItem item = _items[startIndex + offset];
                    rowControl = CreateItemButton(item);
                }
                else
                {
                    rowControl = CreateEmptyRow();
                }

                rowControl.Bounds = new Rectangle(Padding.Left, y, contentWidth, PopupItemHeight);
                Controls.Add(rowControl);
                y += PopupItemHeight + PopupGap;
            }

            if (GetPageCount() > 1)
            {
                FlowLayoutPanel pagerPanel = new FlowLayoutPanel
                {
                    WrapContents = false,
                    AutoSize = false,
                    Margin = Padding.Empty,
                    Padding = Padding.Empty,
                    BackColor = PopupSurfaceColor,
                    Bounds = new Rectangle(Padding.Left, y, contentWidth, PageButtonHeight)
                };

                for (int pageIndex = 0; pageIndex < GetPageCount(); pageIndex++)
                {
                    int currentPage = pageIndex;
                    FixedBorderButton pageButton = CreatePageButton(currentPage);
                    pageButton.Click += (s, e) =>
                    {
                        _currentPage = currentPage;
                        RenderPage();
                    };

                    pagerPanel.Controls.Add(pageButton);
                }

                Controls.Add(pagerPanel);
            }

            ResumeLayout();
        }

        private FixedBorderButton CreateItemButton(MainPanelPromptSelectionItem item)
        {
            bool isSelected = string.Equals(item.Id, GetSelectedId(), StringComparison.OrdinalIgnoreCase);
            FixedBorderButton button = new FixedBorderButton
            {
                Text = item.Label ?? string.Empty,
                Font = _itemFont,
                BackColor = isSelected ? PopupSelectedColor : PopupSurfaceColor,
                PressedBackColor = PopupPressedColor,
                ForeColor = Color.Black,
                FlatStyle = FlatStyle.Flat,
                Margin = Padding.Empty,
                Padding = new Padding(PopupItemLeftPadding, 0, PopupItemRightPadding, 0),
                TabStop = false,
                TextFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
            };

            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseDownBackColor = PopupPressedColor;
            button.FlatAppearance.MouseOverBackColor = button.BackColor;
            button.FlatAppearance.CheckedBackColor = button.BackColor;
            button.Click += (s, e) =>
            {
                _selectionCallback(item);
                Close();
            };

            return button;
        }

        private Control CreateEmptyRow()
        {
            Panel panel = new Panel
            {
                BackColor = PopupSurfaceColor,
                Margin = Padding.Empty,
                Padding = Padding.Empty
            };

            return panel;
        }

        private FixedBorderButton CreatePageButton(int pageIndex)
        {
            bool isCurrentPage = pageIndex == _currentPage;
            FixedBorderButton button = new FixedBorderButton
            {
                Text = (pageIndex + 1).ToString(),
                Size = new Size(PageButtonWidth, PageButtonHeight),
                Font = _pageFont,
                BackColor = isCurrentPage ? PopupSelectedColor : PopupSurfaceColor,
                PressedBackColor = PopupPressedColor,
                ForeColor = Color.Black,
                FlatStyle = FlatStyle.Flat,
                Margin = new Padding(0, 0, PageButtonGap, 0),
                Padding = Padding.Empty,
                TabStop = false,
                TextFlags = TextFormatFlags.HorizontalCenter | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.NoPrefix
            };

            button.FlatAppearance.BorderSize = 0;
            button.FlatAppearance.MouseDownBackColor = PopupPressedColor;
            button.FlatAppearance.MouseOverBackColor = button.BackColor;
            button.FlatAppearance.CheckedBackColor = button.BackColor;
            return button;
        }

        private Rectangle CalculatePopupBounds(Control owner)
        {
            Form ownerForm = owner.FindForm();
            Rectangle screenBounds = Screen.FromControl(owner).WorkingArea;
            int preferredX = owner.PointToScreen(new Point(owner.Width, 0)).X - PopupHorizontalInset - _popupWidth;
            int x = ownerForm == null
                ? preferredX
                : Math.Min(preferredX, ownerForm.Bounds.Left + PopupHorizontalInset);
            int y = ownerForm == null
                ? owner.PointToScreen(Point.Empty).Y + 6
                : ownerForm.Bounds.Top + 6;

            x = Math.Max(screenBounds.Left, Math.Min(x, screenBounds.Right - _popupWidth));
            y = Math.Max(screenBounds.Top, Math.Min(y, screenBounds.Bottom - _popupHeight));
            return new Rectangle(x, y, _popupWidth, _popupHeight);
        }

        private int CalculatePopupHeight()
        {
            int visibleRowCount = Math.Min(ItemsPerPage, Math.Max(1, _items.Count));
            int listHeight = (visibleRowCount * PopupItemHeight) + (Math.Max(0, visibleRowCount - 1) * PopupGap);
            int pagerHeight = GetPageCount() > 1 ? PopupGap + PageButtonHeight : 0;
            return Padding.Vertical + listHeight + pagerHeight;
        }

        private int MeasurePopupWidth()
        {
            int pageWidth = GetPageCount() <= 1
                ? 0
                : (GetPageCount() * (PageButtonWidth + PageButtonGap)) - PageButtonGap + (PopupBorderThickness * 2);

            return Math.Max(PopupMinWidth, pageWidth);
        }

        private int GetPageCount()
        {
            return Math.Max(1, (_items.Count + ItemsPerPage - 1) / ItemsPerPage);
        }

        private string GetSelectedId()
        {
            return _selectedId;
        }
    }
}
