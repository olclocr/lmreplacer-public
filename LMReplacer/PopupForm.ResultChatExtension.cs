using System;
using System.Drawing;
using System.Windows.Forms;

namespace LMReplacer
{
    public partial class PopupForm
    {
        private bool _resultChatButtonHooked;

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            HookResultChatButton();
        }

        private void HookResultChatButton()
        {
            if (_resultChatButtonHooked || button1 == null)
            {
                return;
            }

            button1.Click += ResultChatButton_Click;
            _resultChatButtonHooked = true;
        }

        private void ResultChatButton_Click(object sender, EventArgs e)
        {
            var item = GetCurrentHistoryItem();
            if (item == null || string.IsNullOrWhiteSpace(item.ReplacementText))
            {
                DiagnosticMessageBox.Show("대화할 Result가 아직 없습니다.", "알림", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (_mainForm == null)
            {
                DiagnosticMessageBox.Show("메인 폼 연결을 찾을 수 없습니다.", "알림", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return;
            }

            var chatForm = new ResultChatForm(_mainForm, item)
            {
                StartPosition = FormStartPosition.Manual
            };

            int x = Math.Min(Math.Max(0, Left + 40), Math.Max(0, Screen.PrimaryScreen.WorkingArea.Right - chatForm.Width));
            int y = Math.Min(Math.Max(0, Top + 40), Math.Max(0, Screen.PrimaryScreen.WorkingArea.Bottom - chatForm.Height));
            chatForm.Location = new Point(x, y);
            chatForm.Show(this);
        }
    }
}
