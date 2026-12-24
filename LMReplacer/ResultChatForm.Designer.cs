namespace LMReplacer
{
    partial class ResultChatForm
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
            DisposeRuntimeResources(disposing);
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
            this.tableLayoutPanelRoot = new System.Windows.Forms.TableLayoutPanel();
            this.tableLayoutPanelHeader = new System.Windows.Forms.TableLayoutPanel();
            this.lblTitle = new System.Windows.Forms.Label();
            this.chkEnableThinking = new System.Windows.Forms.CheckBox();
            this.flpChatLog = new System.Windows.Forms.FlowLayoutPanel();
            this.txtUserInput = new System.Windows.Forms.TextBox();
            this.btnSend = new System.Windows.Forms.Button();
            this.lblStatus = new System.Windows.Forms.Label();
            this.tableLayoutPanel1 = new System.Windows.Forms.TableLayoutPanel();
            this.tableLayoutPanelRoot.SuspendLayout();
            this.tableLayoutPanelHeader.SuspendLayout();
            this.tableLayoutPanel1.SuspendLayout();
            this.SuspendLayout();
            // 
            // tableLayoutPanelRoot
            // 
            this.tableLayoutPanelRoot.ColumnCount = 1;
            this.tableLayoutPanelRoot.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this.tableLayoutPanelRoot.Controls.Add(this.tableLayoutPanelHeader, 0, 0);
            this.tableLayoutPanelRoot.Controls.Add(this.flpChatLog, 0, 1);
            this.tableLayoutPanelRoot.Controls.Add(this.tableLayoutPanel1, 0, 2);
            this.tableLayoutPanelRoot.Dock = System.Windows.Forms.DockStyle.Fill;
            this.tableLayoutPanelRoot.Location = new System.Drawing.Point(10, 10);
            this.tableLayoutPanelRoot.Name = "tableLayoutPanelRoot";
            this.tableLayoutPanelRoot.RowCount = 3;
            this.tableLayoutPanelRoot.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 34F));
            this.tableLayoutPanelRoot.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this.tableLayoutPanelRoot.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Absolute, 110F));
            this.tableLayoutPanelRoot.Size = new System.Drawing.Size(979, 856);
            this.tableLayoutPanelRoot.TabIndex = 0;
            // 
            // tableLayoutPanelHeader
            // 
            this.tableLayoutPanelHeader.ColumnCount = 2;
            this.tableLayoutPanelHeader.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this.tableLayoutPanelHeader.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle());
            this.tableLayoutPanelHeader.Controls.Add(this.lblTitle, 0, 0);
            this.tableLayoutPanelHeader.Controls.Add(this.chkEnableThinking, 1, 0);
            this.tableLayoutPanelHeader.Dock = System.Windows.Forms.DockStyle.Fill;
            this.tableLayoutPanelHeader.Location = new System.Drawing.Point(3, 3);
            this.tableLayoutPanelHeader.Name = "tableLayoutPanelHeader";
            this.tableLayoutPanelHeader.RowCount = 1;
            this.tableLayoutPanelHeader.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 100F));
            this.tableLayoutPanelHeader.Size = new System.Drawing.Size(973, 28);
            this.tableLayoutPanelHeader.TabIndex = 0;
            // 
            // lblTitle
            // 
            this.lblTitle.Dock = System.Windows.Forms.DockStyle.Fill;
            this.lblTitle.Font = new System.Drawing.Font("맑은 고딕", 9F, System.Drawing.FontStyle.Bold);
            this.lblTitle.Location = new System.Drawing.Point(3, 0);
            this.lblTitle.Name = "lblTitle";
            this.lblTitle.Size = new System.Drawing.Size(864, 28);
            this.lblTitle.TabIndex = 0;
            this.lblTitle.Text = "Result 대화";
            this.lblTitle.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // chkEnableThinking
            // 
            this.chkEnableThinking.Anchor = System.Windows.Forms.AnchorStyles.Right;
            this.chkEnableThinking.AutoSize = true;
            this.chkEnableThinking.Location = new System.Drawing.Point(873, 6);
            this.chkEnableThinking.Name = "chkEnableThinking";
            this.chkEnableThinking.Size = new System.Drawing.Size(97, 16);
            this.chkEnableThinking.TabIndex = 1;
            this.chkEnableThinking.Text = "Gemma 사고";
            this.chkEnableThinking.UseVisualStyleBackColor = true;
            // 
            // flpChatLog
            // 
            this.flpChatLog.AutoScroll = true;
            this.flpChatLog.BackColor = System.Drawing.Color.White;
            this.flpChatLog.BorderStyle = System.Windows.Forms.BorderStyle.FixedSingle;
            this.flpChatLog.Dock = System.Windows.Forms.DockStyle.Fill;
            this.flpChatLog.FlowDirection = System.Windows.Forms.FlowDirection.TopDown;
            this.flpChatLog.Font = new System.Drawing.Font("맑은 고딕", 9F);
            this.flpChatLog.Location = new System.Drawing.Point(3, 37);
            this.flpChatLog.Name = "flpChatLog";
            this.flpChatLog.Padding = new System.Windows.Forms.Padding(10);
            this.flpChatLog.Size = new System.Drawing.Size(973, 706);
            this.flpChatLog.TabIndex = 1;
            this.flpChatLog.WrapContents = false;
            // 
            // txtUserInput
            // 
            this.txtUserInput.AcceptsReturn = true;
            this.txtUserInput.Dock = System.Windows.Forms.DockStyle.Fill;
            this.txtUserInput.Font = new System.Drawing.Font("맑은 고딕", 9F);
            this.txtUserInput.Location = new System.Drawing.Point(3, 3);
            this.txtUserInput.Multiline = true;
            this.txtUserInput.Name = "txtUserInput";
            this.txtUserInput.ScrollBars = System.Windows.Forms.ScrollBars.Vertical;
            this.txtUserInput.Size = new System.Drawing.Size(867, 71);
            this.txtUserInput.TabIndex = 0;
            // 
            // btnSend
            // 
            this.btnSend.Dock = System.Windows.Forms.DockStyle.Fill;
            this.btnSend.Location = new System.Drawing.Point(876, 3);
            this.btnSend.Name = "btnSend";
            this.btnSend.Size = new System.Drawing.Size(94, 71);
            this.btnSend.TabIndex = 1;
            this.btnSend.Text = "전송";
            this.btnSend.UseVisualStyleBackColor = true;
            // 
            // lblStatus
            // 
            this.lblStatus.ForeColor = System.Drawing.Color.DimGray;
            this.lblStatus.Location = new System.Drawing.Point(3, 80);
            this.lblStatus.Margin = new System.Windows.Forms.Padding(3);
            this.lblStatus.Name = "lblStatus";
            this.lblStatus.Size = new System.Drawing.Size(786, 21);
            this.lblStatus.TabIndex = 2;
            this.lblStatus.Text = "대기 중";
            this.lblStatus.TextAlign = System.Drawing.ContentAlignment.MiddleLeft;
            // 
            // tableLayoutPanel1
            // 
            this.tableLayoutPanel1.ColumnCount = 2;
            this.tableLayoutPanel1.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 89.72251F));
            this.tableLayoutPanel1.ColumnStyles.Add(new System.Windows.Forms.ColumnStyle(System.Windows.Forms.SizeType.Percent, 10.27749F));
            this.tableLayoutPanel1.Controls.Add(this.lblStatus, 0, 1);
            this.tableLayoutPanel1.Controls.Add(this.btnSend, 1, 0);
            this.tableLayoutPanel1.Controls.Add(this.txtUserInput, 0, 0);
            this.tableLayoutPanel1.Dock = System.Windows.Forms.DockStyle.Fill;
            this.tableLayoutPanel1.Location = new System.Drawing.Point(3, 749);
            this.tableLayoutPanel1.Name = "tableLayoutPanel1";
            this.tableLayoutPanel1.RowCount = 2;
            this.tableLayoutPanel1.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 74.03846F));
            this.tableLayoutPanel1.RowStyles.Add(new System.Windows.Forms.RowStyle(System.Windows.Forms.SizeType.Percent, 25.96154F));
            this.tableLayoutPanel1.Size = new System.Drawing.Size(973, 104);
            this.tableLayoutPanel1.TabIndex = 2;
            // 
            // ResultChatForm
            // 
            this.AutoScaleDimensions = new System.Drawing.SizeF(7F, 12F);
            this.AutoScaleMode = System.Windows.Forms.AutoScaleMode.Font;
            this.ClientSize = new System.Drawing.Size(999, 876);
            this.Controls.Add(this.tableLayoutPanelRoot);
            this.MinimumSize = new System.Drawing.Size(720, 520);
            this.Name = "ResultChatForm";
            this.Padding = new System.Windows.Forms.Padding(10);
            this.Text = "Result 에 대해 AI와 대화";
            this.tableLayoutPanelRoot.ResumeLayout(false);
            this.tableLayoutPanelHeader.ResumeLayout(false);
            this.tableLayoutPanelHeader.PerformLayout();
            this.tableLayoutPanel1.ResumeLayout(false);
            this.tableLayoutPanel1.PerformLayout();
            this.ResumeLayout(false);

        }

        #endregion

        private System.Windows.Forms.TableLayoutPanel tableLayoutPanelRoot;
        private System.Windows.Forms.TableLayoutPanel tableLayoutPanelHeader;
        private System.Windows.Forms.Label lblTitle;
        private System.Windows.Forms.CheckBox chkEnableThinking;
        private System.Windows.Forms.FlowLayoutPanel flpChatLog;
        private System.Windows.Forms.TextBox txtUserInput;
        private System.Windows.Forms.Button btnSend;
        private System.Windows.Forms.Label lblStatus;
        private System.Windows.Forms.TableLayoutPanel tableLayoutPanel1;
    }
}
