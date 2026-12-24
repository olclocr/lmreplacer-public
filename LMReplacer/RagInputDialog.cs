using System;
using System.Drawing;
using System.Windows.Forms;

namespace LMReplacer
{
    public partial class RagInputDialog
    {
        public string RagContent { get; set; }

        public RagInputDialog(string initialContent)
        {
            InitializeComponent();
            txtRagContent.Text = initialContent ?? "";
            this.StartPosition = FormStartPosition.CenterParent;
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            this.RagContent = txtRagContent.Text;
            this.DialogResult = DialogResult.OK;
            this.Close();
        }

        private void btnCancel_Click(object sender, EventArgs e)
        {
            this.DialogResult = DialogResult.Cancel;
            this.Close();
        }
    }
}
