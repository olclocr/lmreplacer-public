using System;
using System.Collections.Generic;
using System.Drawing;
using System.Linq;
using System.Text;
using System.Windows.Forms;

namespace LMReplacer
{
    internal sealed class PromptHubImportReviewDialog : Form
    {
        private readonly CheckedListBox _approvedTools;
        private readonly CheckedListBox _activatedTools;

        public static PromptHubImportDecision ShowReview(
            Control owner,
            PromptHubImportPreparation preparation)
        {
            PromptHubImportDecision decision = null;
            Action showDialog = () =>
            {
                using (var dialog =
                    new PromptHubImportReviewDialog(preparation))
                {
                    if (dialog.ShowDialog(owner) == DialogResult.OK)
                    {
                        decision = dialog.CreateDecision();
                    }
                }
            };

            if (owner != null && owner.InvokeRequired)
            {
                owner.Invoke(showDialog);
            }
            else
            {
                showDialog();
            }

            return decision;
        }

        public PromptHubImportReviewDialog(
            PromptHubImportPreparation preparation)
        {
            if (preparation == null)
            {
                throw new ArgumentNullException(nameof(preparation));
            }

            Text = "PromptHub 가져오기 도구 검토";
            StartPosition = FormStartPosition.CenterParent;
            MinimumSize = new Size(760, 620);
            Size = new Size(920, 760);
            ShowIcon = false;
            ShowInTaskbar = false;

            var layout = new TableLayoutPanel
            {
                Dock = DockStyle.Fill,
                ColumnCount = 2,
                RowCount = 5,
                Padding = new Padding(12)
            };
            layout.ColumnStyles.Add(
                new ColumnStyle(SizeType.Percent, 50f));
            layout.ColumnStyles.Add(
                new ColumnStyle(SizeType.Percent, 50f));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            layout.RowStyles.Add(
                new RowStyle(SizeType.Percent, 58f));
            layout.RowStyles.Add(
                new RowStyle(SizeType.Percent, 21f));
            layout.RowStyles.Add(
                new RowStyle(SizeType.Percent, 21f));
            layout.RowStyles.Add(new RowStyle(SizeType.AutoSize));
            Controls.Add(layout);

            var warningLabel = new Label
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                Padding = new Padding(0, 0, 0, 8),
                Text =
                    "아래 원격 도구 정의와 내장 기능을 검토하세요. " +
                    "체크하지 않은 도구는 가져온 프롬프트에 허용되지 않습니다. " +
                    "새 원격 스크립트는 별도로 활성화하지 않으면 " +
                    "비활성 상태로 저장되며 설정의 Tool 탭에서 나중에 활성화할 수 있습니다."
            };
            layout.Controls.Add(warningLabel, 0, 0);
            layout.SetColumnSpan(warningLabel, 2);

            var details = new TextBox
            {
                Dock = DockStyle.Fill,
                Multiline = true,
                ReadOnly = true,
                ScrollBars = ScrollBars.Both,
                WordWrap = false,
                Font = new Font(FontFamily.GenericMonospace, 9f),
                Text = BuildReviewText(preparation)
            };
            layout.Controls.Add(details, 0, 1);
            layout.SetColumnSpan(details, 2);

            _approvedTools = new CheckedListBox
            {
                Dock = DockStyle.Fill,
                CheckOnClick = true
            };
            foreach (PromptHubImportedToolReview review in
                (preparation.ToolReviews ??
                 new List<PromptHubImportedToolReview>())
                .Where(item => item.CanApproveDefinition))
            {
                _approvedTools.Items.Add(
                    new ToolReviewChoice(review, false),
                    false);
            }

            var approvalGroup = new GroupBox
            {
                Dock = DockStyle.Fill,
                Text = "이 프롬프트에 허용할 도구"
            };
            approvalGroup.Controls.Add(_approvedTools);
            layout.Controls.Add(approvalGroup, 0, 2);
            layout.SetColumnSpan(approvalGroup, 2);

            _activatedTools = new CheckedListBox
            {
                Dock = DockStyle.Fill,
                CheckOnClick = true
            };
            foreach (PromptHubImportedToolReview review in
                (preparation.ToolReviews ??
                 new List<PromptHubImportedToolReview>())
                .Where(item => item.CanActivateRemoteDefinition))
            {
                _activatedTools.Items.Add(
                    new ToolReviewChoice(review, true),
                    false);
            }

            var activationGroup = new GroupBox
            {
                Dock = DockStyle.Fill,
                Text =
                    "지금 활성화할 새 원격 스크립트 " +
                    "(선택하지 않으면 비활성 저장)"
            };
            activationGroup.Controls.Add(_activatedTools);
            layout.Controls.Add(activationGroup, 0, 3);
            layout.SetColumnSpan(activationGroup, 2);

            var cancelButton = new Button
            {
                AutoSize = true,
                DialogResult = DialogResult.Cancel,
                Text = "취소"
            };
            var importButton = new Button
            {
                AutoSize = true,
                DialogResult = DialogResult.OK,
                Text = "검토 후 가져오기"
            };
            var buttons = new FlowLayoutPanel
            {
                AutoSize = true,
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.RightToLeft,
                WrapContents = false
            };
            buttons.Controls.Add(importButton);
            buttons.Controls.Add(cancelButton);
            layout.Controls.Add(buttons, 0, 4);
            layout.SetColumnSpan(buttons, 2);

            AcceptButton = importButton;
            CancelButton = cancelButton;
        }

        public PromptHubImportDecision CreateDecision()
        {
            List<string> activatedNames = CheckedNames(_activatedTools);
            List<string> approvedNames = CheckedNames(_approvedTools);
            foreach (string activatedName in activatedNames)
            {
                if (!approvedNames.Contains(
                    activatedName,
                    StringComparer.OrdinalIgnoreCase))
                {
                    approvedNames.Add(activatedName);
                }
            }

            return new PromptHubImportDecision
            {
                Confirmed = true,
                ApprovedToolNames = approvedNames,
                ActivatedImportedToolNames = activatedNames
            };
        }

        internal static string BuildReviewText(
            PromptHubImportPreparation preparation)
        {
            var builder = new StringBuilder();
            builder.AppendLine("PromptHub import review");
            builder.AppendLine(
                "Prompt: " +
                (preparation.ImportedPrompt?.Title ?? string.Empty));
            builder.AppendLine(
                "Publisher: " +
                (preparation.SourceCreatorId ?? string.Empty));
            builder.AppendLine(
                "Prompt ID: " +
                (preparation.SourcePromptId ?? string.Empty));
            builder.AppendLine(
                "Hub: " +
                (preparation.SourceHubUrl ?? string.Empty));
            builder.AppendLine();

            if (preparation.ToolReviews == null ||
                preparation.ToolReviews.Count == 0)
            {
                builder.AppendLine("Requested tools: none");
                return builder.ToString();
            }

            foreach (PromptHubImportedToolReview review in
                preparation.ToolReviews)
            {
                builder.AppendLine(new string('=', 72));
                builder.AppendLine("Name: " + review.Name);
                builder.AppendLine(
                    "Type: " +
                    DescribeReview(review));
                if (review.IsBuiltInCapability)
                {
                    builder.AppendLine(
                        "Built-in capability: " +
                        review.BuiltInCapabilityDescription);
                }

                if (review.ExistingLocalTool != null)
                {
                    builder.AppendLine(
                        "Existing local tool: preserved, " +
                        (review.ExistingLocalTool.IsActive
                            ? "active"
                            : "inactive"));
                }

                if (review.RemoteDefinition != null)
                {
                    ToolDefinitionValidationResult validation =
                        ToolDefinitionValidator.ValidateDefinition(
                            review.RemoteDefinition);
                    builder.AppendLine(
                        "Validation: " +
                        (validation.IsValid
                            ? "valid"
                            : "invalid; quarantined"));
                    if (!validation.IsValid)
                    {
                        builder.AppendLine(
                            "Validation error: " +
                            validation.ErrorMessage);
                    }

                    builder.AppendLine("Description:");
                    builder.AppendLine(
                        review.RemoteDefinition.Description ??
                        string.Empty);
                    builder.AppendLine("Parameters JSON:");
                    builder.AppendLine(
                        review.RemoteDefinition.ParametersJson ??
                        string.Empty);
                    builder.AppendLine("Remote Script Body:");
                    builder.AppendLine(
                        review.RemoteDefinition.ScriptBody ??
                        string.Empty);
                }
                else
                {
                    builder.AppendLine(
                        "Remote definition: name only");
                }

                builder.AppendLine();
            }

            return builder.ToString();
        }

        private static string DescribeReview(
            PromptHubImportedToolReview review)
        {
            if (review.IsBuiltInCapability)
            {
                return "built-in capability";
            }

            if (review.HasExistingLocalTool)
            {
                return review.HasRemoteDefinition
                    ? "existing local tool; remote definition will not overwrite it"
                    : "existing local tool";
            }

            return review.HasRemoteDefinition
                ? "new remote script; inactive unless explicitly activated"
                : "name-only request; no local definition";
        }

        private static List<string> CheckedNames(
            CheckedListBox list)
        {
            return list.CheckedItems
                .OfType<ToolReviewChoice>()
                .Select(item => item.Review.Name)
                .Where(name => !string.IsNullOrWhiteSpace(name))
                .ToList();
        }

        private sealed class ToolReviewChoice
        {
            private readonly bool _activationChoice;

            public ToolReviewChoice(
                PromptHubImportedToolReview review,
                bool activationChoice)
            {
                Review = review;
                _activationChoice = activationChoice;
            }

            public PromptHubImportedToolReview Review { get; }

            public override string ToString()
            {
                string prefix;
                if (Review.IsBuiltInCapability)
                {
                    prefix = "내장 기능";
                }
                else if (Review.HasExistingLocalTool)
                {
                    prefix = "기존 로컬 도구";
                }
                else if (Review.HasRemoteDefinition)
                {
                    prefix = _activationChoice
                        ? "원격 스크립트 활성화"
                        : "새 원격 도구";
                }
                else
                {
                    prefix = "정의 없음";
                }

                return "[" + prefix + "] " + Review.Name;
            }
        }
    }
}
