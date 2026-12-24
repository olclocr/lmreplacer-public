using System;
using System.Drawing;
using System.Windows.Forms;

namespace LMReplacer
{
    internal sealed class UpdatePromptForm : Form
    {
        public UpdatePromptChoice Choice { get; private set; }

        public UpdatePromptForm(ApplicationUpdateInfo updateInfo, string currentBuildDate)
        {
            Choice = UpdatePromptChoice.None;
            Initialize(updateInfo, currentBuildDate);
        }

        private void Initialize(ApplicationUpdateInfo updateInfo, string currentBuildDate)
        {
            Text = "LMReplacer 업데이트";
            StartPosition = FormStartPosition.CenterParent;
            FormBorderStyle = FormBorderStyle.FixedDialog;
            MaximizeBox = false;
            MinimizeBox = false;
            ShowInTaskbar = false;
            ClientSize = new Size(520, 270);
            Font = new Font("맑은 고딕", 9F, FontStyle.Regular, GraphicsUnit.Point, 129);

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch
            {
            }

            var root = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 1,
                RowCount = 4,
                Padding = new Padding(18),
            };
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 42F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 54F));
            root.RowStyles.Add(new RowStyle(SizeType.Percent, 100F));
            root.RowStyles.Add(new RowStyle(SizeType.Absolute, 46F));

            var titleLabel = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleLeft,
                Font = new Font(Font.FontFamily, 14F, FontStyle.Bold),
                Text = "새 빌드가 있습니다."
            };

            string latestBuildDate = updateInfo == null ? string.Empty : updateInfo.BuildDate;
            var buildLabel = new Label
            {
                Dock = DockStyle.Fill,
                AutoSize = false,
                TextAlign = ContentAlignment.MiddleLeft,
                Text = string.Format(
                    "현재 빌드: {0}\n최신 빌드: {1}",
                    FormatBuildTimestamp(currentBuildDate),
                    FormatBuildTimestamp(latestBuildDate))
            };

            string notes = updateInfo == null ? string.Empty : updateInfo.ReleaseNotes;
            if (string.IsNullOrWhiteSpace(notes))
            {
                notes = "업데이트를 설치하면 프로그램이 종료된 뒤 새 빌드로 다시 실행됩니다.";
            }

            if (updateInfo != null && !updateInfo.HasRequiredFiles)
            {
                notes += Environment.NewLine + Environment.NewLine + "WebHub에 업데이트 파일이 아직 모두 준비되지 않았습니다.";
            }

            var notesBox = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                BorderStyle = BorderStyle.FixedSingle,
                ScrollBars = ScrollBars.Vertical,
                Text = notes
            };

            var buttons = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false,
                Padding = new Padding(0, 8, 0, 0)
            };

            var updateButton = CreateButton("업데이트 실행", 112);
            updateButton.Enabled = updateInfo != null && updateInfo.HasRequiredFiles;
            updateButton.Click += (sender, args) =>
            {
                Choice = UpdatePromptChoice.UpdateNow;
                DialogResult = DialogResult.OK;
                Close();
            };

            var cancelButton = CreateButton("취소", 84);
            cancelButton.Click += (sender, args) =>
            {
                Choice = UpdatePromptChoice.Cancel;
                DialogResult = DialogResult.Cancel;
                Close();
            };

            buttons.Controls.Add(updateButton);
            buttons.Controls.Add(cancelButton);

            root.Controls.Add(titleLabel, 0, 0);
            root.Controls.Add(buildLabel, 0, 1);
            root.Controls.Add(notesBox, 0, 2);
            root.Controls.Add(buttons, 0, 3);
            Controls.Add(root);

            AcceptButton = updateButton.Enabled ? updateButton : cancelButton;
            CancelButton = cancelButton;
        }

        private static Button CreateButton(string text, int width)
        {
            return new Button
            {
                Text = text,
                Width = width,
                Height = 30,
                Margin = new Padding(6, 0, 0, 0),
                UseVisualStyleBackColor = true
            };
        }

        private static string FormatBuildTimestamp(string rawValue)
        {
            DateTimeOffset timestamp;
            if (!ApplicationVersionInfo.TryParseBuildTimestamp(rawValue, out timestamp))
            {
                return string.IsNullOrWhiteSpace(rawValue) ? "알 수 없음" : rawValue;
            }

            return ApplicationVersionInfo.FormatBuildTime(timestamp.LocalDateTime);
        }
    }
}