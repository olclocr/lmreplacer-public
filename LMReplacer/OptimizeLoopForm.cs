using System;
using System.Text;
using System.Windows.Forms;
using System.Threading.Tasks;
using System.Collections.Generic;
using Newtonsoft.Json.Linq;
using System.Linq;
using System.IO;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace LMReplacer
{
    public partial class OptimizeLoopForm
    {
        private PromptItem _prompt;
        private ServerSettings _settings;
        private string _reportFilePath;
        private string _finalRecommendedPrompt;
        private string _finalRecommendationResult;
        private List<string> _allLogs = new List<string>();
        private System.Threading.CancellationTokenSource _cts;

        public OptimizeLoopForm()
        {
            InitializeComponent();
            ConfigureResponsiveLayout();
        }

        public OptimizeLoopForm(PromptItem prompt, ServerSettings settings) : this()
        {
            _prompt = prompt;
            _settings = settings;

            this.Load += OptimizeLoopForm_Load;
            
            chkShowApiKey.CheckedChanged += ChkShowApiKey_CheckedChanged;
            btnCancel.Click += BtnCancel_Click;
            btnRunLoop.Click += BtnRunLoop_Click;
            btnViewReport.Click += BtnViewReport_Click;
            btnApply.Click += BtnApply_Click;
            btnCancelLoop.Click += (s, ev) => _cts?.Cancel();
        }

        private void OptimizeLoopForm_Load(object sender, EventArgs e)
        {
            if (DesignTimeHelper.IsDesignMode(this) || _prompt == null)
            {
                return;
            }

            if (_settings != null)
            {
                txtApiServer.Text = _settings.BaseUrl;
                txtApiKey.Text = _settings.ApiKey;
                textModelName.Text = _settings.ModelName;
            }

            
            txtOriginalPrompt.Text = _prompt.Prompt;
            ApplyResponsiveLayout();
        }

        private void ConfigureResponsiveLayout()
        {
            if (DesignTimeHelper.IsDesignMode(this))
            {
                return;
            }

            AutoScroll = true;
            MinimumSize = new System.Drawing.Size(1100, 820);
            if (ClientSize.Height < 940)
            {
                ClientSize = new System.Drawing.Size(Math.Max(ClientSize.Width, 1261), 940);
            }

            ClientSizeChanged += (s, e) => ApplyResponsiveLayout();
            Shown += (s, e) => ApplyResponsiveLayout();
        }

        private void ApplyResponsiveLayout()
        {
            if (DesignTimeHelper.IsDesignMode(this) || IsDisposed)
            {
                return;
            }

            SuspendLayout();
            try
            {
                const int margin = 12;
                const int gap = 12;
                const int labelGap = 4;

                int leftLabelWidth = Math.Max(label10.PreferredWidth, Math.Max(label1.PreferredWidth, label2.PreferredWidth));
                int rightLabelWidth = Math.Max(label12.PreferredWidth, Math.Max(label8.PreferredWidth, Math.Max(label9.PreferredWidth, label11.PreferredWidth)));
                int numericWidth = Math.Max(120, numLoopCount.Width);
                int stepWidth = Math.Max(120, numStepDelay.Width);
                int fieldHeight = Math.Max(txtApiServer.Height, numLoopCount.Height);
                int leftValueX = margin + leftLabelWidth + 8;
                int rightX = leftValueX + numericWidth + (gap * 2);
                int rightValueX = rightX + rightLabelWidth + 8;
                int rightValueWidth = Math.Max(320, ClientSize.Width - rightValueX - margin);

                int row1Y = margin;
                int row2Y = row1Y + fieldHeight + gap;
                int row3Y = row2Y + fieldHeight + gap;
                int row4Y = row3Y + fieldHeight + gap;

                label1.Location = new System.Drawing.Point(leftValueX - label1.PreferredWidth - 8, row1Y + 4);
                numLoopCount.SetBounds(leftValueX, row1Y, numericWidth, numLoopCount.Height);
                label2.Location = new System.Drawing.Point(leftValueX - label2.PreferredWidth - 8, row2Y + 4);
                numBranchCount.SetBounds(leftValueX, row2Y, numericWidth, numBranchCount.Height);
                label10.Location = new System.Drawing.Point(leftValueX - label10.PreferredWidth - 8, row3Y + 4);
                numValidateCount.SetBounds(leftValueX, row3Y, numericWidth, numValidateCount.Height);

                label8.Location = new System.Drawing.Point(rightValueX - label8.PreferredWidth - 8, row1Y + 4);
                txtApiServer.SetBounds(rightValueX, row1Y, rightValueWidth, txtApiServer.Height);

                int apiKeyWidth = Math.Max(220, rightValueWidth - chkShowApiKey.Width - 8);
                label9.Location = new System.Drawing.Point(rightValueX - label9.PreferredWidth - 8, row2Y + 4);
                txtApiKey.SetBounds(rightValueX, row2Y, apiKeyWidth, txtApiKey.Height);
                chkShowApiKey.Location = new System.Drawing.Point(txtApiKey.Right + 8, row2Y + 2);

                label11.Location = new System.Drawing.Point(rightValueX - label11.PreferredWidth - 8, row3Y + 4);
                textModelName.SetBounds(rightValueX, row3Y, rightValueWidth, textModelName.Height);

                label12.Location = new System.Drawing.Point(rightValueX - label12.PreferredWidth - 8, row4Y + 4);
                numStepDelay.SetBounds(rightValueX, row4Y, stepWidth, numStepDelay.Height);

                int headerBottom = row4Y + fieldHeight;
                int buttonHeight = Math.Max(btnRunLoop.Height, Math.Max(btnCancel.Height, btnViewReport.Height));
                int contentTop = headerBottom + gap;
                int footerY = ClientSize.Height - margin - buttonHeight;
                int availableContentHeight = Math.Max(360, footerY - contentTop - gap);
                int colWidth = Math.Max(360, (ClientSize.Width - (margin * 2) - gap) / 2);
                int rightColumnX = margin + colWidth + gap;
                int rowHeight = Math.Max(120, (availableContentHeight - (gap * 2)) / 3);
                int contentLabelHeight = Math.Max(label3.PreferredHeight, label13.PreferredHeight);
                int textBoxHeight = Math.Max(90, rowHeight - contentLabelHeight - labelGap);

                LayoutContentRow(label3, txtInputText, margin, contentTop, colWidth, contentLabelHeight, textBoxHeight, labelGap);
                LayoutContentRow(label13, txtRecommendationReport, rightColumnX, contentTop, colWidth, contentLabelHeight, textBoxHeight, labelGap);

                int row2ContentY = contentTop + rowHeight + gap;
                LayoutContentRow(label4, txtOriginalPrompt, margin, row2ContentY, colWidth, contentLabelHeight, textBoxHeight, labelGap);
                LayoutContentRow(label6, txtRecommendedPrompt, rightColumnX, row2ContentY, colWidth, contentLabelHeight, textBoxHeight, labelGap);

                int row3ContentY = row2ContentY + rowHeight + gap;
                LayoutContentRow(label5, txtIdealAnswer, margin, row3ContentY, colWidth, contentLabelHeight, textBoxHeight, labelGap);
                LayoutContentRow(label7, txtRecommendationResult, rightColumnX, row3ContentY, colWidth, contentLabelHeight, textBoxHeight, labelGap);

                btnRunLoop.Location = new System.Drawing.Point(margin, footerY);
                btnCancelLoop.Location = new System.Drawing.Point(btnRunLoop.Right + gap, footerY);

                int rightButtonX = ClientSize.Width - margin;
                PositionRightAlignedButton(btnCancel, ref rightButtonX, footerY, gap);
                PositionRightAlignedButton(btnApply, ref rightButtonX, footerY, gap);
                PositionRightAlignedButton(btnViewReport, ref rightButtonX, footerY, gap);

                AutoScrollMinSize = new System.Drawing.Size(Math.Max(1100, rightColumnX + colWidth + margin), footerY + buttonHeight + margin);
            }
            finally
            {
                ResumeLayout(true);
            }
        }

        private static void LayoutContentRow(Label label, Control content, int x, int y, int width, int labelHeight, int contentHeight, int labelGap)
        {
            label.Location = new System.Drawing.Point(x, y);
            content.SetBounds(x, y + labelHeight + labelGap, width, contentHeight);
        }

        private static void PositionRightAlignedButton(Control control, ref int cursorX, int y, int gap)
        {
            cursorX -= control.Width;
            control.Location = new System.Drawing.Point(cursorX, y);
            cursorX -= gap;
        }

        private void ChkShowApiKey_CheckedChanged(object sender, EventArgs e)
        {
            txtApiKey.PasswordChar = chkShowApiKey.Checked ? '\0' : '*';
        }

        private void BtnCancel_Click(object sender, EventArgs e)
        {
            this.DialogResult = DialogResult.Cancel;
            this.Close();
        }

        private void BtnApply_Click(object sender, EventArgs e)
        {
            if (!string.IsNullOrEmpty(_finalRecommendedPrompt))
            {
                _prompt.Prompt = _finalRecommendedPrompt;
                this.DialogResult = DialogResult.OK;
                this.Close();
            }
            else
            {
                DiagnosticMessageBox.Show("적용할 추천 프롬프트가 없습니다. 먼저 개선 루프를 실행해주세요.", "알림");
            }
        }

        private void BtnViewReport_Click(object sender, EventArgs e)
        {
            if (!string.IsNullOrEmpty(_reportFilePath) && File.Exists(_reportFilePath))
            {
                Process.Start(new ProcessStartInfo(_reportFilePath) { UseShellExecute = true });
            }
            else
            {
                DiagnosticMessageBox.Show("보고서 파일이 아직 생성되지 않았습니다.", "알림");
            }
        }

        private async void BtnRunLoop_Click(object sender, EventArgs e)
        {
            if (string.IsNullOrWhiteSpace(txtInputText.Text) || string.IsNullOrWhiteSpace(txtIdealAnswer.Text))
            {
                DiagnosticMessageBox.Show("입력 텍스트와 모범 답안을 입력해주세요.", "알림");
                return;
            }

            btnRunLoop.Enabled = false;
            btnApply.Enabled = false;
            btnViewReport.Enabled = false;
            btnCancelLoop.Enabled = true;
            _allLogs.Clear();
            _cts = new System.Threading.CancellationTokenSource();
            
            try
            {
                await RunOptimizationLoopAsync(_cts.Token);
                DiagnosticMessageBox.Show("프롬프트 개선 루프가 완료되었습니다.", "완료");
            }
            catch (OperationCanceledException)
            {
                DiagnosticMessageBox.Show("사용자에 의해 루프 실행이 취소되었습니다.", "취소");
            }
            catch (Exception ex)
            {
                DiagnosticMessageBox.Show($"루프 실행 중 오류 발생: {ex.Message}", "오류", exception: ex);
            }
            finally
            {
                btnRunLoop.Enabled = true;
                btnCancelLoop.Enabled = false;
                _cts?.Dispose();
                _cts = null;
            }
        }

        private async Task RunOptimizationLoopAsync(System.Threading.CancellationToken ct)
        {
            int loopCount = (int)numLoopCount.Value;
            int branchCount = (int)numBranchCount.Value;
            int validateCount = (int)numValidateCount.Value;
            ServerSettings execSettings = new ServerSettings {
                BaseUrl = _settings.BaseUrl,
                ApiKey = _settings.ApiKey,
                ModelName = _settings.ModelName,
                ServiceProvider = _settings.ServiceProvider,
                PromptHubUrl = _settings.PromptHubUrl,
                BaseSystemPrompt = _settings.BaseSystemPrompt,
                SystemPrompts = _settings.SystemPrompts,
                UseSystemTools = _settings.UseSystemTools,
                Temperature = _settings.Temperature,
                UseModelDefaultTemperature = _settings.UseModelDefaultTemperature
            };

            ServerSettings optSettings = new ServerSettings {
                BaseUrl = txtApiServer.Text,
                ApiKey = txtApiKey.Text,
                ModelName = textModelName.Text,
                ServiceProvider = _settings.ServiceProvider,
                BaseSystemPrompt = _settings.BaseSystemPrompt,
                SystemPrompts = _settings.SystemPrompts,
                UseSystemTools = false, // Opt API doesn't need execution tools
                Temperature = _settings.Temperature,
                UseModelDefaultTemperature = _settings.UseModelDefaultTemperature
            };

            var execApi = new OpenAiApiService(execSettings);
            var optApi = new OpenAiApiService(optSettings);

            StringBuilder report = new StringBuilder();
            report.AppendLine("# 자동 프롬프트 개선 보고서");
            report.AppendLine($"실행 일시: {DateTime.Now}");
            report.AppendLine($"루프 횟수: {loopCount}, 분기 횟수: {branchCount}, 검증 횟수: {validateCount}");
            report.AppendLine($"검증 모델 (Client): {execSettings.ModelName}");
            report.AppendLine($"개선 모델 (Optimizer): {optSettings.ModelName}\n");

            // 1. Baseline Evaluation
            txtRecommendedPrompt.Text = "기준 프롬프트 평가 중 (1회)...";
            await ApplyStepDelayAsync(ct);
            string baselineResult = await RunValidationAsync(execApi, txtOriginalPrompt.Text, txtInputText.Text, 1, ct);
            report.AppendLine("## [Baseline] 기준 프롬프트 테스트");
            report.AppendLine($"원문 프롬프트: {txtOriginalPrompt.Text}\n");
            report.AppendLine($"결과:\n{baselineResult}\n");

            var selectionState = new OptimizationSelectionState
            {
                Prompt = txtOriginalPrompt.Text,
                Result = baselineResult,
                Feedback = ""
            };

            
            string guideContent = GetCombinedGuideContent();
            string tag = ExtractTagFromRegex(_settings.ExtractionRegex);
            string closingTag = tag.Replace("<", "</");
            string strictRules = PromptOptimizationRequestBuilder.BuildStrictRules(_prompt, tag, closingTag);

            // Loop
            for (int i = 1; i <= loopCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                txtRecommendedPrompt.Text = $"루프 {i}/{loopCount} - 추천안 {branchCount}개 생성 중...";
                txtRecommendationResult.Text = "";
                
                string promptToOptimizer = PromptOptimizationRequestBuilder.BuildCandidates(
                    new OptimizationCandidateRequest
                    {
                        GuideContent = guideContent,
                        StrictRules = strictRules,
                        CurrentPrompt = selectionState.Prompt,
                        InputText = txtInputText.Text,
                        IdealAnswer = txtIdealAnswer.Text,
                        CurrentResult = selectionState.Result,
                        PreviousFeedback = selectionState.Feedback,
                        Tools = _prompt.Tools,
                        BranchCount = branchCount
                    });
                
                await ApplyStepDelayAsync(ct);
                _allLogs.Add($"--- [Optimizer Request Loop {i}] ---\n{promptToOptimizer}");
                var optResponse = await optApi.GetCompletionAsync(promptToOptimizer, "You are an expert prompt engineer. Return ONLY a valid JSON object starting with '{'.", true, null, 0.7);
                if (optResponse.Choices == null || optResponse.Choices.Count == 0) throw new Exception("Improvement API returned empty response.");
                
                string content = optResponse.Choices[0].Message.Content;
                _allLogs.Add($"--- [Optimizer Response Loop {i}] ---\n{content}");
                List<string> candidates = PromptOptimizationResponseParser.ParseCandidates(
                    content, ex => LoggingService.AppendToLog("Optimizer Parse Error", ex.Message));

                report.AppendLine($"## Loop {i}");
                List<string> candidateResults = new List<string>();

                for (int c = 0; c < candidates.Count; c++)
                {
                    ct.ThrowIfCancellationRequested();
                    string candidate = candidates[c];
                    txtRecommendedPrompt.Text = $"루프 {i}/{loopCount} - 후보 {c+1}/{candidates.Count} 검증 중... ({validateCount}회 반복)";
                    
                    string valResult = await RunValidationAsync(execApi, candidate, txtInputText.Text, validateCount, ct);
                    candidateResults.Add($"[후보 {c+1} 프롬프트]\n{candidate}\n\n[결과들]\n{valResult}");
                    report.AppendLine($"### 후보 {c+1}");
                    report.AppendLine($"프롬프트: {candidate}\n");
                    report.AppendLine($"결과요약:\n{valResult}");
                }

                txtRecommendedPrompt.Text = $"루프 {i}/{loopCount} - 결과 분석 및 최고 후보 선정 중...";
                string selectionPrompt = PromptOptimizationRequestBuilder.BuildSelection(
                    new OptimizationSelectionRequest
                    {
                        CandidateCount = candidates.Count,
                        IdealAnswer = txtIdealAnswer.Text,
                        CandidateResults = candidateResults
                    });
                await ApplyStepDelayAsync(ct);
                _allLogs.Add($"--- [Selection Request Loop {i}] ---\n{selectionPrompt}");
                var selResponse = await optApi.GetCompletionAsync(selectionPrompt, "You are an expert prompt evaluator. Return ONLY a valid JSON object.", true, null, 0.2);
                string selContent = selResponse.Choices[0].Message.Content;
                _allLogs.Add($"--- [Selection Response Loop {i}] ---\n{selContent}");
                
                PromptOptimizationResponseParser.ApplySelection(
                    selContent, candidates, selectionState,
                    ex => LoggingService.AppendToLog("Best Prompt Parse Error", ex.Message));
                
                report.AppendLine($"\n### Loop {i} 중간 선정 결과");
                report.AppendLine(selectionState.Feedback);
                report.AppendLine($"선정된 프롬프트:\n{selectionState.Prompt}\n");
            }

            // Final Assignment & Re-validation
            txtRecommendedPrompt.Text = "최종 선정 프롬프트 검증 중...";
            _finalRecommendedPrompt = selectionState.Prompt;
            string finalValResults = await RunValidationAsync(execApi, _finalRecommendedPrompt, txtInputText.Text, validateCount, ct);
            
            _finalRecommendationResult = finalValResults;
            string finalReport = selectionState.Feedback;

            txtRecommendedPrompt.Text = _finalRecommendedPrompt;
            txtRecommendationResult.Text = _finalRecommendationResult;
            txtRecommendationReport.Text = finalReport;

            btnApply.Enabled = true;
            btnViewReport.Enabled = true;

            // Save report
            report.AppendLine("\n--- [전체 메시지 송수신 기록] ---");
            foreach (var log in _allLogs)
            {
                report.AppendLine(log);
                report.AppendLine("-----------------------------------");
            }

            _reportFilePath = PromptOptimizationReportFile.CreatePath();
            PromptOptimizationReportFile.Write(_reportFilePath, report.ToString());
        }

        private async Task<string> RunValidationAsync(OpenAiApiService api, string promptToTest, string input, int validateCount, System.Threading.CancellationToken ct)
        {
            StringBuilder sb = new StringBuilder();
            
            for (int i = 0; i < validateCount; i++)
            {
                ct.ThrowIfCancellationRequested();
                string combinedMsg = $"{promptToTest}\n\n[사용자 입력 텍스트]:\n{input}";
                await ApplyStepDelayAsync(ct);
                
                _allLogs.Add($"--- [Validation Request {i+1}] ---\n{combinedMsg}");
                double? targetTemperature = _settings.UseModelDefaultTemperature ? (double?)null : _settings.Temperature;
                var res = await api.GetCompletionAsync(combinedMsg, SystemPromptCatalog.Resolve(_prompt, _settings), false, _prompt.EnableThinking, targetTemperature, PromptItem.IsToolUseDisabled(_prompt), _prompt.Tools);
                string outText = res.Choices?[0]?.Message?.Content ?? "API 응답 내용 없음 또는 연결 오류";
                _allLogs.Add($"--- [Validation Response {i+1}] ---\n{outText}");

                sb.AppendLine($"--- [시도 {i+1} 결과] ---");
                sb.AppendLine(outText);
                sb.AppendLine();
            }
            return sb.ToString();
        }

        private async Task ApplyStepDelayAsync(System.Threading.CancellationToken ct)
        {
            int delayMs = (int)numStepDelay.Value;
            if (delayMs > 0)
            {
                await Task.Delay(delayMs, ct);
            }
        }

        private string GetCombinedGuideContent()
        {
            return PromptRefinementPromptBuilder.BuildOptimizationGuideContent();
        }

        private string ExtractTagFromRegex(string regex)
        {
            return PromptRefinementPromptBuilder.ExtractTagFromRegex(regex);
        }
    }
}
