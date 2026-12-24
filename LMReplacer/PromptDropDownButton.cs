using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Windows.Forms;

namespace LMReplacer
{
    internal sealed partial class PromptDropDownButton : FixedBorderButton
    {
        private readonly List<MainPanelPromptSelectionItem> _items = new List<MainPanelPromptSelectionItem>();
        private MainPanelPromptSelectionItem _selectedItem;
        private PromptDropDownPopupForm _popupForm;

        public PromptDropDownButton()
        {
            TextFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix;
            PlaceholderText = "Select Prompt";
            TabStop = false;
        }

        public event EventHandler SelectionChanged;
        public event EventHandler ExecuteRequested;

        public string PlaceholderText { get; set; }

        private bool _executeEnabled = true;
        public bool ExecuteEnabled
        {
            get { return _executeEnabled; }
            set
            {
                if (_executeEnabled == value) return;
                _executeEnabled = value;
                UpdateCaption();
                Invalidate();
            }
        }

        internal bool CanRelayClick
        {
            get { return _selectedItem != null && ExecuteEnabled; }
        }

        internal bool CanSelectPrompt
        {
            get { return Enabled && _items.Count > 0; }
        }

        public string SelectedId
        {
            get { return _selectedItem == null ? string.Empty : _selectedItem.Id; }
        }

        public void SetItems(IEnumerable<MainPanelPromptSelectionItem> items, string selectedId)
        {
            ClosePopup();
            _items.Clear();
            _items.AddRange((items ?? Enumerable.Empty<MainPanelPromptSelectionItem>()).Where(item => item != null));
            _selectedItem = _items.FirstOrDefault(item => string.Equals(item.Id, selectedId, StringComparison.OrdinalIgnoreCase));
            if (_selectedItem == null && _items.Count > 0)
            {
                _selectedItem = _items[0];
            }

            UpdateCaption();
            Invalidate();
        }

        protected override void OnClick(EventArgs e)
        {
            base.OnClick(e);

            if (!Enabled)
            {
                return;
            }

            if (IsPopupOpen())
            {
                ClosePopup();
            }

            if (_items.Count == 0)
            {
                return;
            }

            if (!ExecuteEnabled)
            {
                return;
            }

            ExecuteRequested?.Invoke(this, EventArgs.Empty);
        }

        internal void ShowPromptSelection()
        {
            if (!CanSelectPrompt)
            {
                return;
            }

            if (_popupForm != null && !_popupForm.IsDisposed)
            {
                return;
            }

            try
            {
                _popupForm = new PromptDropDownPopupForm(_items, SelectedId, Font, OnPopupItemSelected);
                _popupForm.FormClosed += PopupForm_FormClosed;
                _popupForm.ShowFor(this);
                Invalidate();
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Prompt Selector Open Failed", ex.ToString());
                ClosePopup();
            }
        }

        protected override void DrawTextContent(PaintEventArgs e, Rectangle textBounds, Color textColor)
        {
            string text = _selectedItem == null ? (PlaceholderText ?? string.Empty) : _selectedItem.Label;
            Color effectiveTextColor = _selectedItem == null || !ExecuteEnabled ? SystemColors.GrayText : textColor;
            TextRenderer.DrawText(e.Graphics, text, Font, textBounds,
                Enabled ? effectiveTextColor : SystemColors.GrayText, CaptionTextFlags);
        }

        protected override void Dispose(bool disposing)
        {
            if (disposing)
            {
                ClosePopup();
                DisposeCaption();
            }

            base.Dispose(disposing);
        }

        private void OnPopupItemSelected(MainPanelPromptSelectionItem item)
        {
            if (item == null)
            {
                return;
            }

            try
            {
                _selectedItem = item;
                UpdateCaption();
                Invalidate();
                SelectionChanged?.Invoke(this, EventArgs.Empty);
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Prompt Selector Selection Failed", ex.ToString());
            }
            finally
            {
                ClosePopup();
            }
        }

        private void PopupForm_FormClosed(object sender, FormClosedEventArgs e)
        {
            if (ReferenceEquals(_popupForm, sender))
            {
                _popupForm.FormClosed -= PopupForm_FormClosed;
                _popupForm = null;
                Invalidate();
            }
        }

        private void ClosePopup()
        {
            if (_popupForm == null)
            {
                return;
            }

            try
            {
                if (!_popupForm.IsDisposed)
                {
                    _popupForm.Close();
                }
            }
            catch
            {
            }
            finally
            {
                _popupForm = null;
                Invalidate();
            }
        }

        private bool IsPopupOpen()
        {
            return _popupForm != null && !_popupForm.IsDisposed;
        }
    }
}
