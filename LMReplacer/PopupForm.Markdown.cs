using System;
using System.Windows.Forms;

namespace LMReplacer
{
    public partial class PopupForm
    {
        private RichTextBox _markdownPreview;
        private bool _showMarkdown;

        private void InitializeMarkdownPreview()
        {
            var host = new Panel { Dock = DockStyle.Fill, Margin = txtAfter.Margin };
            tableLayoutPanel1.Controls.Remove(txtAfter);
            tableLayoutPanel1.Controls.Add(host, 1, 1);
            txtAfter.Margin = Padding.Empty;
            host.Controls.Add(txtAfter);
            _markdownPreview = new RichTextBox
            {
                Dock = DockStyle.Fill,
                ReadOnly = true,
                DetectUrls = false,
                BackColor = txtAfter.BackColor,
                ForeColor = txtAfter.ForeColor,
                Font = txtAfter.Font,
                BorderStyle = txtAfter.BorderStyle,
                Visible = false
            };
            host.Controls.Add(_markdownPreview);
            btnMD.Text = "마크다운";
            btnMD.Click += (sender, args) =>
            {
                try { _popupUiStateService.SetShowMarkdown(!_showMarkdown); }
                catch (Exception ex)
                {
                    LoggingService.AppendToLog("Popup view mode save failed", ex.ToString());
                    DiagnosticMessageBox.Show("보기 모드를 저장하지 못했습니다: " + ex.Message, "설정 저장 실패", exception: ex);
                    return;
                }
                _showMarkdown = !_showMarkdown;
                RefreshMarkdownPreview();
            };
            txtAfter.TextChanged += (sender, args) =>
            {
                if (_showMarkdown) RefreshMarkdownPreview();
            };
            _showMarkdown = _popupUiStateService.Load().ShowMarkdown;
            RefreshMarkdownPreview();
        }

        private void RefreshMarkdownPreview()
        {
            if (_showMarkdown)
                MarkdownTextRenderer.RenderInto(_markdownPreview, txtAfter.Text);
            _markdownPreview.Visible = _showMarkdown;
            txtAfter.Visible = !_showMarkdown;
            btnMD.Text = _showMarkdown ? "일반 텍스트" : "마크다운";
        }
    }
}
