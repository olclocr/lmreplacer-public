namespace LMReplacer
{
    public partial class OptimizeLoopForm
    {
        /// <summary>
        /// Required designer variable.
        /// </summary>
        private System.ComponentModel.IContainer components = null;

        /// <summary>
        /// Clean up any resources being used.
        /// </summary>
        /// <param name="disposing">true if managed resources should be disposed; otherwise, false.</param>
        protected override void Dispose(bool disposing)
        {
            if (disposing && (components != null))
            {
                components.Dispose();
            }
            base.Dispose(disposing);
        }

        #region Windows Form Designer generated code

        /// <summary>
        /// Required method for Designer support - do not modify
        /// the contents of this method with the code editor.
        /// </summary>
        private void InitializeComponent()
        {
            this.label1 = new System.Windows.Forms.Label();
            this.label2 = new System.Windows.Forms.Label();
            this.btnViewReport = new System.Windows.Forms.Button();
            this.btnApply = new System.Windows.Forms.Button();
            this.btnCancel = new System.Windows.Forms.Button();
            this.numBranchCount = new System.Windows.Forms.NumericUpDown();
            this.numLoopCount = new System.Windows.Forms.NumericUpDown();
            this.txtOriginalPrompt = new System.Windows.Forms.TextBox();
            this.txtInputText = new System.Windows.Forms.TextBox();
            this.txtRecommendedPrompt = new System.Windows.Forms.TextBox();
            this.label3 = new System.Windows.Forms.Label();
            this.label4 = new System.Windows.Forms.Label();
            this.txtIdealAnswer = new System.Windows.Forms.TextBox();
            this.label5 = new System.Windows.Forms.Label();
            this.txtRecommendationResult = new System.Windows.Forms.TextBox();
            this.label6 = new System.Windows.Forms.Label();
            this.label7 = new System.Windows.Forms.Label();
            this.btnRunLoop = new System.Windows.Forms.Button();
            this.txtApiServer = new System.Windows.Forms.TextBox();
            this.txtApiKey = new System.Windows.Forms.TextBox();
            this.label8 = new System.Windows.Forms.Label();
            this.label9 = new System.Windows.Forms.Label();
            this.chkShowApiKey = new System.Windows.Forms.CheckBox();
            this.label10 = new System.Windows.Forms.Label();
            this.numValidateCount = new System.Windows.Forms.NumericUpDown();
            this.textModelName = new System.Windows.Forms.TextBox();
            this.label11 = new System.Windows.Forms.Label();
            this.numStepDelay = new System.Windows.Forms.NumericUpDown();
            this.label12 = new System.Windows.Forms.Label();
            this.btnCancelLoop = new System.Windows.Forms.Button();
            this.label13 = new System.Windows.Forms.Label();
            this.txtRecommendationReport = new System.Windows.Forms.TextBox();
            ((System.ComponentModel.ISupportInitialize)(this.numBranchCount)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numLoopCount)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numValidateCount)).BeginInit();
            ((System.ComponentModel.ISupportInitialize)(this.numStepDelay)).BeginInit();
            this.SuspendLayout();
            // 
            // label1
            // 
            this.label1.AutoSize = true;
            this.label1.Location = new System.Drawing.Point(61, 15);
            this.label1.Name = "label1";
            this.label1.Size = new System.Drawing.Size(57, 12);
            this.label1.TabIndex = 0;
            this.label1.Text = "루프 횟수";
            // 
            // label2
            // 
            this.label2.AutoSize = true;
            this.label2.Location = new System.Drawing.Point(61, 42);
            this.label2.Name = "label2";
            this.label2.Size = new System.Drawing.Size(57, 12);
            this.label2.TabIndex = 1;
            this.label2.Text = "분기 횟수";
            // 
            // btnViewReport
            // 
            this.btnViewReport.Location = new System.Drawing.Point(870, 947);
            this.btnViewReport.Name = "btnViewReport";
            this.btnViewReport.Size = new System.Drawing.Size(142, 23);
            this.btnViewReport.TabIndex = 2;
            this.btnViewReport.Text = "보고서 전문 보기";
            this.btnViewReport.UseVisualStyleBackColor = true;
            // 
            // btnApply
            // 
            this.btnApply.Location = new System.Drawing.Point(1018, 947);
            this.btnApply.Name = "btnApply";
            this.btnApply.Size = new System.Drawing.Size(136, 23);
            this.btnApply.TabIndex = 3;
            this.btnApply.Text = "추천된 프롬프트적용";
            this.btnApply.UseVisualStyleBackColor = true;
            // 
            // btnCancel
            // 
            this.btnCancel.Location = new System.Drawing.Point(1160, 947);
            this.btnCancel.Name = "btnCancel";
            this.btnCancel.Size = new System.Drawing.Size(75, 23);
            this.btnCancel.TabIndex = 4;
            this.btnCancel.Text = "취소";
            this.btnCancel.UseVisualStyleBackColor = true;
            // 
            // numBranchCount
            // 
            this.numBranchCount.Location = new System.Drawing.Point(124, 40);
            this.numBranchCount.Name = "numBranchCount";
            this.numBranchCount.Size = new System.Drawing.Size(120, 21);
            this.numBranchCount.TabIndex = 6;
            this.numBranchCount.Value = new decimal(new int[] {
            2,
            0,
            0,
            0});
            // 
            // numLoopCount
            // 
            this.numLoopCount.Location = new System.Drawing.Point(124, 13);
            this.numLoopCount.Name = "numLoopCount";
            this.numLoopCount.Size = new System.Drawing.Size(120, 21);
            this.numLoopCount.TabIndex = 7;
            this.numLoopCount.Value = new decimal(new int[] {
            2,
            0,
            0,
            0});
            // 
            // txtOriginalPrompt
            // 
            this.txtOriginalPrompt.Location = new System.Drawing.Point(12, 399);
            this.txtOriginalPrompt.Multiline = true;
            this.txtOriginalPrompt.Name = "txtOriginalPrompt";
            this.txtOriginalPrompt.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtOriginalPrompt.Size = new System.Drawing.Size(548, 253);
            this.txtOriginalPrompt.TabIndex = 8;
            // 
            // txtInputText
            // 
            this.txtInputText.Location = new System.Drawing.Point(12, 120);
            this.txtInputText.Multiline = true;
            this.txtInputText.Name = "txtInputText";
            this.txtInputText.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtInputText.Size = new System.Drawing.Size(548, 253);
            this.txtInputText.TabIndex = 11;
            // 
            // txtRecommendedPrompt
            // 
            this.txtRecommendedPrompt.Location = new System.Drawing.Point(687, 399);
            this.txtRecommendedPrompt.Multiline = true;
            this.txtRecommendedPrompt.Name = "txtRecommendedPrompt";
            this.txtRecommendedPrompt.ReadOnly = true;
            this.txtRecommendedPrompt.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtRecommendedPrompt.Size = new System.Drawing.Size(548, 253);
            this.txtRecommendedPrompt.TabIndex = 12;
            // 
            // label3
            // 
            this.label3.AutoSize = true;
            this.label3.Location = new System.Drawing.Point(13, 102);
            this.label3.Name = "label3";
            this.label3.Size = new System.Drawing.Size(69, 12);
            this.label3.TabIndex = 13;
            this.label3.Text = "입력 텍스트";
            // 
            // label4
            // 
            this.label4.AutoSize = true;
            this.label4.Location = new System.Drawing.Point(15, 384);
            this.label4.Name = "label4";
            this.label4.Size = new System.Drawing.Size(81, 12);
            this.label4.TabIndex = 14;
            this.label4.Text = "원본 프롬프트";
            // 
            // txtIdealAnswer
            // 
            this.txtIdealAnswer.Location = new System.Drawing.Point(12, 683);
            this.txtIdealAnswer.Multiline = true;
            this.txtIdealAnswer.Name = "txtIdealAnswer";
            this.txtIdealAnswer.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtIdealAnswer.Size = new System.Drawing.Size(548, 253);
            this.txtIdealAnswer.TabIndex = 15;
            // 
            // label5
            // 
            this.label5.AutoSize = true;
            this.label5.Location = new System.Drawing.Point(15, 668);
            this.label5.Name = "label5";
            this.label5.Size = new System.Drawing.Size(57, 12);
            this.label5.TabIndex = 16;
            this.label5.Text = "모범 답안";
            // 
            // txtRecommendationResult
            // 
            this.txtRecommendationResult.Location = new System.Drawing.Point(687, 683);
            this.txtRecommendationResult.Multiline = true;
            this.txtRecommendationResult.Name = "txtRecommendationResult";
            this.txtRecommendationResult.ReadOnly = true;
            this.txtRecommendationResult.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtRecommendationResult.Size = new System.Drawing.Size(548, 253);
            this.txtRecommendationResult.TabIndex = 17;
            // 
            // label6
            // 
            this.label6.AutoSize = true;
            this.label6.Location = new System.Drawing.Point(685, 384);
            this.label6.Name = "label6";
            this.label6.Size = new System.Drawing.Size(81, 12);
            this.label6.TabIndex = 18;
            this.label6.Text = "추천 프롬프트";
            // 
            // label7
            // 
            this.label7.AutoSize = true;
            this.label7.Location = new System.Drawing.Point(685, 668);
            this.label7.Name = "label7";
            this.label7.Size = new System.Drawing.Size(137, 12);
            this.label7.TabIndex = 19;
            this.label7.Text = "추천 프롬프트 작동 결과";
            // 
            // btnRunLoop
            // 
            this.btnRunLoop.Location = new System.Drawing.Point(272, 942);
            this.btnRunLoop.Name = "btnRunLoop";
            this.btnRunLoop.Size = new System.Drawing.Size(177, 23);
            this.btnRunLoop.TabIndex = 20;
            this.btnRunLoop.Text = "프롬프트 개선 루프 실행";
            this.btnRunLoop.UseVisualStyleBackColor = true;
            // 
            // txtApiServer
            // 
            this.txtApiServer.Location = new System.Drawing.Point(384, 11);
            this.txtApiServer.Name = "txtApiServer";
            this.txtApiServer.Size = new System.Drawing.Size(533, 21);
            this.txtApiServer.TabIndex = 21;
            // 
            // txtApiKey
            // 
            this.txtApiKey.Location = new System.Drawing.Point(324, 39);
            this.txtApiKey.Name = "txtApiKey";
            this.txtApiKey.PasswordChar = '*';
            this.txtApiKey.Size = new System.Drawing.Size(537, 21);
            this.txtApiKey.TabIndex = 22;
            // 
            // label8
            // 
            this.label8.AutoSize = true;
            this.label8.Location = new System.Drawing.Point(270, 14);
            this.label8.Name = "label8";
            this.label8.Size = new System.Drawing.Size(108, 12);
            this.label8.TabIndex = 23;
            this.label8.Text = "개선 실행 API 서버";
            // 
            // label9
            // 
            this.label9.AutoSize = true;
            this.label9.Location = new System.Drawing.Point(270, 41);
            this.label9.Name = "label9";
            this.label9.Size = new System.Drawing.Size(48, 12);
            this.label9.TabIndex = 24;
            this.label9.Text = "API key";
            // 
            // chkShowApiKey
            // 
            this.chkShowApiKey.AutoSize = true;
            this.chkShowApiKey.Location = new System.Drawing.Point(867, 41);
            this.chkShowApiKey.Name = "chkShowApiKey";
            this.chkShowApiKey.Size = new System.Drawing.Size(72, 16);
            this.chkShowApiKey.TabIndex = 25;
            this.chkShowApiKey.Text = "key 보기";
            this.chkShowApiKey.UseVisualStyleBackColor = true;
            // 
            // label10
            // 
            this.label10.AutoSize = true;
            this.label10.Location = new System.Drawing.Point(21, 69);
            this.label10.Name = "label10";
            this.label10.Size = new System.Drawing.Size(97, 12);
            this.label10.TabIndex = 26;
            this.label10.Text = "추천안 검증 횟수";
            // 
            // numValidateCount
            // 
            this.numValidateCount.Location = new System.Drawing.Point(124, 67);
            this.numValidateCount.Name = "numValidateCount";
            this.numValidateCount.Size = new System.Drawing.Size(120, 21);
            this.numValidateCount.TabIndex = 27;
            this.numValidateCount.Value = new decimal(new int[] {
            2,
            0,
            0,
            0});
            // 
            // textModelName
            // 
            this.textModelName.Location = new System.Drawing.Point(324, 66);
            this.textModelName.Name = "textModelName";
            this.textModelName.Size = new System.Drawing.Size(537, 21);
            this.textModelName.TabIndex = 28;
            // 
            // label11
            // 
            this.label11.AutoSize = true;
            this.label11.Location = new System.Drawing.Point(270, 69);
            this.label11.Name = "label11";
            this.label11.Size = new System.Drawing.Size(57, 12);
            this.label11.TabIndex = 29;
            this.label11.Text = "모델 이름";
            // 
            // numStepDelay
            // 
            this.numStepDelay.Increment = new decimal(new int[] {
            100,
            0,
            0,
            0});
            this.numStepDelay.Location = new System.Drawing.Point(373, 93);
            this.numStepDelay.Maximum = new decimal(new int[] {
            60000,
            0,
            0,
            0});
            this.numStepDelay.Name = "numStepDelay";
            this.numStepDelay.Size = new System.Drawing.Size(120, 21);
            this.numStepDelay.TabIndex = 30;
            this.numStepDelay.Value = new decimal(new int[] {
            500,
            0,
            0,
            0});
            // 
            // label12
            // 
            this.label12.AutoSize = true;
            this.label12.Location = new System.Drawing.Point(270, 95);
            this.label12.Name = "label12";
            this.label12.Size = new System.Drawing.Size(97, 12);
            this.label12.TabIndex = 31;
            this.label12.Text = "단계별 지연(ms)";
            // 
            // btnCancelLoop
            // 
            this.btnCancelLoop.Enabled = false;
            this.btnCancelLoop.Location = new System.Drawing.Point(455, 942);
            this.btnCancelLoop.Name = "btnCancelLoop";
            this.btnCancelLoop.Size = new System.Drawing.Size(100, 23);
            this.btnCancelLoop.TabIndex = 32;
            this.btnCancelLoop.Text = "실행 취소";
            this.btnCancelLoop.UseVisualStyleBackColor = true;
            // 
            // label13
            // 
            this.label13.AutoSize = true;
            this.label13.Location = new System.Drawing.Point(685, 102);
            this.label13.Name = "label13";
            this.label13.Size = new System.Drawing.Size(129, 12);
            this.label13.TabIndex = 33;
            this.label13.Text = "추천 이유 보고 및 제안";
            // 
            // txtRecommendationReport
            // 
            this.txtRecommendationReport.Location = new System.Drawing.Point(687, 120);
            this.txtRecommendationReport.Multiline = true;
            this.txtRecommendationReport.Name = "txtRecommendationReport";
            this.txtRecommendationReport.ReadOnly = true;
            this.txtRecommendationReport.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtRecommendationReport.Size = new System.Drawing.Size(548, 253);
            this.txtRecommendationReport.TabIndex = 34;
            // 
            // OptimizeLoopForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 15F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(1261, 856);
            this.Font = new System.Drawing.Font("맑은 고딕", 9F, System.Drawing.FontStyle.Regular, System.Drawing.GraphicsUnit.Point, ((byte)(129)));
            this.Controls.Add(this.txtRecommendationReport);
            this.Controls.Add(this.label13);
            this.Controls.Add(this.btnCancelLoop);
            this.Controls.Add(this.label12);
            this.Controls.Add(this.numStepDelay);
            this.Controls.Add(this.label11);
            this.Controls.Add(this.textModelName);
            this.Controls.Add(this.numValidateCount);
            this.Controls.Add(this.label10);
            this.Controls.Add(this.chkShowApiKey);
            this.Controls.Add(this.label9);
            this.Controls.Add(this.label8);
            this.Controls.Add(this.txtApiKey);
            this.Controls.Add(this.txtApiServer);
            this.Controls.Add(this.btnRunLoop);
            this.Controls.Add(this.label7);
            this.Controls.Add(this.label6);
            this.Controls.Add(this.txtRecommendationResult);
            this.Controls.Add(this.label5);
            this.Controls.Add(this.txtIdealAnswer);
            this.Controls.Add(this.label4);
            this.Controls.Add(this.label3);
            this.Controls.Add(this.txtRecommendedPrompt);
            this.Controls.Add(this.txtInputText);
            this.Controls.Add(this.txtOriginalPrompt);
            this.Controls.Add(this.numLoopCount);
            this.Controls.Add(this.numBranchCount);
            this.Controls.Add(this.btnCancel);
            this.Controls.Add(this.btnApply);
            this.Controls.Add(this.btnViewReport);
            this.Controls.Add(this.label2);
            this.Controls.Add(this.label1);
            this.Name = "OptimizeLoopForm";
            this.StartPosition = System.Windows.Forms.FormStartPosition.CenterParent;
            this.Text = "자동 프롬프트 개선 루프";
            ((System.ComponentModel.ISupportInitialize)(this.numBranchCount)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numLoopCount)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numValidateCount)).EndInit();
            ((System.ComponentModel.ISupportInitialize)(this.numStepDelay)).EndInit();
            this.ResumeLayout(false);
            this.PerformLayout();

        }

        #endregion

        private System.Windows.Forms.Label label1;
        private System.Windows.Forms.Label label2;
        private System.Windows.Forms.Button btnViewReport;
        private System.Windows.Forms.Button btnApply;
        private System.Windows.Forms.Button btnCancel;
        private System.Windows.Forms.NumericUpDown numBranchCount;
        private System.Windows.Forms.NumericUpDown numLoopCount;
        private System.Windows.Forms.TextBox txtOriginalPrompt;
        private System.Windows.Forms.TextBox txtInputText;
        private System.Windows.Forms.TextBox txtRecommendedPrompt;
        private System.Windows.Forms.Label label3;
        private System.Windows.Forms.Label label4;
        private System.Windows.Forms.TextBox txtIdealAnswer;
        private System.Windows.Forms.Label label5;
        private System.Windows.Forms.TextBox txtRecommendationResult;
        private System.Windows.Forms.Label label6;
        private System.Windows.Forms.Label label7;
        private System.Windows.Forms.Button btnRunLoop;
        private System.Windows.Forms.TextBox txtApiServer;
        private System.Windows.Forms.TextBox txtApiKey;
        private System.Windows.Forms.Label label8;
        private System.Windows.Forms.Label label9;
        private System.Windows.Forms.CheckBox chkShowApiKey;
        private System.Windows.Forms.Label label10;
        private System.Windows.Forms.NumericUpDown numValidateCount;
        private System.Windows.Forms.TextBox textModelName;
        private System.Windows.Forms.Label label11;
        private System.Windows.Forms.NumericUpDown numStepDelay;
        private System.Windows.Forms.Label label12;
        private System.Windows.Forms.Button btnCancelLoop;
        private System.Windows.Forms.Label label13;
        private System.Windows.Forms.TextBox txtRecommendationReport;
    }
}
