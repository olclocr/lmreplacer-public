using System;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Runtime.CompilerServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace LMReplacer
{
    internal static class DiagnosticMessageBox
    {
        public static DialogResult Show(
            string message,
            string caption = ApplicationVersionInfo.AppName,
            MessageBoxButtons buttons = MessageBoxButtons.OK,
            MessageBoxIcon icon = MessageBoxIcon.None,
            IWin32Window owner = null,
            Exception exception = null,
            string details = null,
            [CallerMemberName] string member = "",
            [CallerFilePath] string file = "",
            [CallerLineNumber] int line = 0)
        {
            if (owner is Control control && control.InvokeRequired)
            {
                return (DialogResult)control.Invoke(new Func<DialogResult>(() =>
                    Show(message, caption, buttons, icon, owner, exception, details, member, file, line)));
            }

            bool question = buttons == MessageBoxButtons.YesNo;
            string source = Path.GetFileName(file) + ":" + line + " (" + member + ")";
            string log = MessageDiagnostics.Format(caption, message, source, details, exception);
            owner = owner ?? Form.ActiveForm;
            using (var dialog = new Form())
            using (var symbol = GetIcon(icon)?.ToBitmap())
            {
                dialog.SuspendLayout();
                dialog.Text = caption;
                dialog.ShowIcon = false;
                dialog.MinimizeBox = false;
                dialog.ShowInTaskbar = owner == null;
                dialog.StartPosition = owner == null ? FormStartPosition.CenterScreen : FormStartPosition.CenterParent;
                dialog.AutoScaleDimensions = new SizeF(96, 96);
                dialog.AutoScaleMode = AutoScaleMode.Dpi;
                dialog.Font = SystemFonts.MessageBoxFont;
                dialog.BackColor = SystemColors.Window;
                dialog.Padding = new Padding(18, 16, 18, 14);
                dialog.MinimumSize = new Size(440, 320);
                dialog.ClientSize = new Size(620, exception == null ? 336 : 440);

                var layout = new TableLayoutPanel { Dock = DockStyle.Fill, ColumnCount = 1, RowCount = 4 };
                layout.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.RowStyles.Add(new RowStyle(SizeType.Percent, 100));
                layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
                layout.Controls.Add(CreateSummary(message, symbol), 0, 0);
                layout.Controls.Add(new Label
                {
                    Text = "진단 로그",
                    AutoSize = true,
                    Margin = new Padding(0, 12, 0, 6)
                }, 0, 1);

                var logBox = new TextBox
                {
                    Name = "diagnosticLog",
                    AccessibleName = "진단 로그",
                    Text = log,
                    ReadOnly = true,
                    Multiline = true,
                    WordWrap = true,
                    ScrollBars = ScrollBars.Vertical,
                    BackColor = SystemColors.Window,
                    Dock = DockStyle.Fill,
                    Margin = Padding.Empty,
                    TabIndex = 0
                };
                layout.Controls.Add(logBox, 0, 2);
                layout.Controls.Add(CreateActions(dialog, logBox, question), 0, 3);
                dialog.Controls.Add(layout);
                dialog.ResumeLayout(true);
                DialogResult result = dialog.ShowDialog(owner);
                if (!question) return DialogResult.OK;
                return result == DialogResult.Yes ? DialogResult.Yes : DialogResult.No;
            }
        }

        private static Control CreateSummary(string message, Bitmap symbol)
        {
            var header = new Panel { Dock = DockStyle.Top, Margin = Padding.Empty };
            var summary = new TextBox
            {
                Name = "message",
                AccessibleName = "메시지",
                ReadOnly = true,
                TabStop = false,
                Multiline = true,
                BorderStyle = BorderStyle.None,
                BackColor = SystemColors.Window,
                Dock = DockStyle.Fill,
                Text = MessageDiagnostics.NormalizeLines(message)
            };
            header.Controls.Add(summary);
            if (symbol != null)
            {
                header.Controls.Add(new PictureBox
                {
                    Dock = DockStyle.Left, Width = 46, Image = symbol, SizeMode = PictureBoxSizeMode.CenterImage
                });
            }

            int height = TextRenderer.MeasureText(summary.Text, SystemFonts.MessageBoxFont, new Size(500, int.MaxValue),
                TextFormatFlags.WordBreak | TextFormatFlags.NoPrefix).Height;
            header.Height = Math.Max(38, Math.Min(100, height + 10));
            summary.ScrollBars = height + 10 > header.Height ? ScrollBars.Vertical : ScrollBars.None;
            return header;
        }

        private static Control CreateActions(Form dialog, TextBox logBox, bool question)
        {
            var actions = new TableLayoutPanel
            {
                Dock = DockStyle.Fill, AutoSize = true, ColumnCount = 4, RowCount = 1,
                Margin = new Padding(0, 14, 0, 0), TabIndex = 1
            };
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.Percent, 100));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));
            actions.ColumnStyles.Add(new ColumnStyle(SizeType.AutoSize));

            var copy = CreateButton("로그 복사", DialogResult.None);
            var status = new Label { AutoSize = true, Anchor = AnchorStyles.Left, Margin = new Padding(8, 0, 0, 0) };
            copy.Click += (sender, args) =>
            {
                bool copied = ClipboardController.SetText(logBox.Text);
                status.Text = copied ? "복사했습니다." : "복사 실패. 다시 시도하세요.";
                status.ForeColor = copied ? SystemColors.ControlText : Color.Firebrick;
            };
            actions.Controls.Add(copy, 0, 0);
            actions.Controls.Add(status, 1, 0);
            var accept = question ? CreateButton("예(&Y)", DialogResult.Yes) : CreateButton("확인", DialogResult.OK);
            actions.Controls.Add(accept, 2, 0);
            dialog.AcceptButton = accept;
            if (question)
            {
                var decline = CreateButton("아니요(&N)", DialogResult.No);
                decline.Margin = new Padding(8, 0, 0, 0);
                actions.Controls.Add(decline, 3, 0);
                dialog.CancelButton = decline;
            }
            else
            {
                dialog.CancelButton = accept;
            }
            dialog.Shown += (sender, args) => accept.Select();
            return actions;
        }

        private static Button CreateButton(string text, DialogResult result)
        {
            return new Button
            {
                Text = text, DialogResult = result, Size = new Size(96, 32),
                Margin = Padding.Empty, UseVisualStyleBackColor = true
            };
        }

        private static Icon GetIcon(MessageBoxIcon icon)
        {
            switch (icon)
            {
                case MessageBoxIcon.Error: return SystemIcons.Error;
                case MessageBoxIcon.Warning: return SystemIcons.Warning;
                case MessageBoxIcon.Question: return SystemIcons.Question;
                case MessageBoxIcon.Information: return SystemIcons.Information;
                default: return null;
            }
        }
    }

    internal static class MessageDiagnostics
    {
        private static readonly Regex Secrets = new Regex(
            @"(?i)(?:\b(?:authorization|(?:x[-_])?api[-_ ]?key|(?:access[-_]?|refresh[-_]?)?token|password|secret|cookie)\b[""']?\s*[:=]\s*|\bBearer\s+|\bsk-)[^\r\n]*",
            RegexOptions.CultureInvariant, TimeSpan.FromMilliseconds(200));

        internal static string NormalizeLines(string text)
        {
            return (text ?? string.Empty).Replace("\r\n", "\n").Replace('\r', '\n').Replace("\n", "\r\n");
        }

        private static string WithoutResponseBody(string text)
        {
            if (string.IsNullOrEmpty(text)) return text;
            int ocr = text.IndexOf("OCR API request failed (Status:", StringComparison.Ordinal);
            int end = ocr < 0 ? -1 : text.IndexOfAny(new[] { '\r', '\n' }, ocr);
            if (end < 0) end = text.IndexOf("Response body:", StringComparison.OrdinalIgnoreCase);
            if (end < 0) end = text.IndexOf("Raw response:", StringComparison.OrdinalIgnoreCase);
            return end < 0 ? text : text.Substring(0, end).TrimEnd() + " [응답 본문 생략]";
        }

        public static string Format(string caption, string message, string source, string details, Exception exception)
        {
            var log = new StringBuilder();
            log.AppendLine(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss zzz") + "  [" + caption + "]");
            log.AppendLine("LMReplacer " + ApplicationVersionInfo.CurrentVersion + "  " + ApplicationVersionInfo.BuildDisplayText);
            log.AppendLine(source);
            log.AppendLine(WithoutResponseBody(message));
            if (!string.IsNullOrWhiteSpace(details) && details != message && details != exception?.Message)
                log.AppendLine(WithoutResponseBody(details));

            for (Exception error = exception; error != null; error = error.InnerException)
            {
                log.AppendLine();
                log.AppendLine(error.GetType().FullName + " (0x" + error.HResult.ToString("X8") + ")");
                if (error != exception || !(message ?? string.Empty).Contains(error.Message ?? string.Empty))
                    log.AppendLine(WithoutResponseBody(error.Message));
                string stack = new StackTrace(error, false).ToString().TrimEnd();
                if (stack.Length > 0) log.AppendLine(stack);
            }

            try
            {
                return Secrets.Replace(NormalizeLines(log.ToString().TrimEnd()), "[인증 정보 숨김]");
            }
            catch (RegexMatchTimeoutException)
            {
                return source + Environment.NewLine + "인증 정보 확인 시간이 초과되어 로그 내용을 숨겼습니다.";
            }
        }
    }
}
