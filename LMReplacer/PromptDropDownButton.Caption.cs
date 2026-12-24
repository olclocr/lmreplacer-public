using System;
using System.Windows.Forms;

namespace LMReplacer
{
    internal sealed partial class PromptDropDownButton
    {
        private const TextFormatFlags CaptionTextFlags = TextFormatFlags.Left | TextFormatFlags.VerticalCenter
            | TextFormatFlags.SingleLine | TextFormatFlags.EndEllipsis | TextFormatFlags.NoPrefix
            | TextFormatFlags.NoPadding | TextFormatFlags.PreserveGraphicsClipping;
        private ToolTip _captionToolTip = CreateCaptionToolTip();
        private Form _captionOwner;
        private IntPtr _captionOwnerHandle;

        private static ToolTip CreateCaptionToolTip()
        {
            return new ToolTip { ShowAlways = true, InitialDelay = 600, ReshowDelay = 100, AutoPopDelay = 5000 };
        }

        internal void UpdateCaption()
        {
            if (_captionToolTip == null || IsDisposed || Disposing) return;
            Form owner = FindForm();
            IntPtr ownerHandle = owner != null && owner.IsHandleCreated ? owner.Handle : IntPtr.Zero;
            if (_captionOwner != owner || _captionOwnerHandle != ownerHandle)
            {
                _captionToolTip.Dispose();
                _captionToolTip = CreateCaptionToolTip();
                _captionOwner = owner;
                _captionOwnerHandle = ownerHandle;
            }
            PromptItem prompt = _selectedItem?.Prompt;
            _captionToolTip.SetToolTip(this, prompt == null ? string.Empty
                : FollowingActionExecutionPlan.FormatShortcut(prompt.Hotkey, prompt.HotkeyModifiers));
        }

        protected override void OnVisibleChanged(EventArgs e)
        {
            if (!Visible) ClosePopup();
            base.OnVisibleChanged(e);
            UpdateCaption();
        }

        protected override void OnEnabledChanged(EventArgs e)
        {
            if (!Enabled) ClosePopup();
            base.OnEnabledChanged(e);
            UpdateCaption();
        }

        private void DisposeCaption()
        {
            _captionToolTip.Dispose();
        }
    }
}
