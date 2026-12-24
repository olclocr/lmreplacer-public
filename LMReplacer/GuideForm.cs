using System;
using System.Drawing;
using System.IO;
using System.Text;
using System.Text.RegularExpressions;
using System.Windows.Forms;

namespace LMReplacer
{
    public partial class GuideForm
    {
        public GuideForm()
        {
            InitializeComponent();
            
            // Apply Premium Aesthetics
            this.BackColor = Color.FromArgb(30, 30, 30);
            this.ForeColor = Color.White;
            this.StartPosition = FormStartPosition.CenterParent;
            this.ShowInTaskbar = false;
        }

        private void GuideForm_Load(object sender, EventArgs e)
        {
            if (DesignTimeHelper.IsDesignMode(this))
            {
                return;
            }

            LoadGuide();
        }

        private void LoadGuide()
        {
            try
            {
                var document = GuideDocumentService.Load();
                webBrowser1.DocumentText = document.Html;
                if (document.HasContent)
                {
                    this.Text = "LM Replacer 통합 가이드 (Prompt & Tool)";
                }
            }
            catch (Exception ex)
            {
                webBrowser1.DocumentText = $"<html><body>Error loading guide: {ex.Message}</body></html>";
            }
        }

        private void btnClose_Click(object sender, EventArgs e)
        {
            this.Close();
        }
    }
}
