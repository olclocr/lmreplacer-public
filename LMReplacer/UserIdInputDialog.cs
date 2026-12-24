using System;
using System.Windows.Forms;

namespace LMReplacer
{
    public partial class UserIdInputDialog
    {
        public string UserId { get; private set; }

        public UserIdInputDialog()
        {
            InitializeComponent();
            Text = "User ID 입력";
            lblMsg.Text = "사용자 ID를 입력하세요. 비워두면 guest로 시작합니다.";
            btnSave.Text = "시작";
            txtUserId.Text = string.Empty;
            AcceptButton = btnSave;
            Shown += (sender, args) =>
            {
                txtUserId.Focus();
                txtUserId.SelectAll();
            };
        }

        private void btnSave_Click(object sender, EventArgs e)
        {
            UserId = Program.NormalizeUserId(txtUserId.Text);
            DialogResult = DialogResult.OK;
            Close();
        }
    }
}