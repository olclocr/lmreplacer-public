using System;
using System.Drawing;
using System.Windows.Forms;

namespace LMReplacer
{
    public partial class SplashForm
    {
        internal const int DefaultDisplayDurationMilliseconds = 5000;

        private Timer _timer;
        private readonly bool _autoClose;

        public SplashForm(string userId = null, bool autoClose = true)
        {
            InitializeComponent();
            _autoClose = autoClose;
            if (DesignTimeHelper.IsDesignMode(this))
            {
                return;
            }

            try
            {
                Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath);
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Splash Icon Error", ex.Message);
            }

            InitializeLabels(userId);

            _timer = new Timer
            {
                Interval = DefaultDisplayDurationMilliseconds
            };
            _timer.Tick += (sender, args) =>
            {
                _timer.Stop();
                Close();
            };
        }

        private void InitializeLabels(string userId)
        {
            label5.Text = "사용자 ID: " + Program.NormalizeUserId(userId);
            label5.BackColor = Color.White;
            label5.ForeColor = Color.DimGray;
            label5.Font = new Font("Segoe UI", 9, FontStyle.Regular);

            label4.Text = "시작: 로컬 설정으로 실행";
            label4.BackColor = Color.White;
            label4.ForeColor = Color.ForestGreen;
            label4.Font = new Font("Segoe UI", 9, FontStyle.Regular);

            label2.Text = ApplicationVersionInfo.BuildDisplayText;
            label2.BackColor = Color.White;
            label2.ForeColor = Color.Gray;
            label2.Font = new Font("Segoe UI", 8, FontStyle.Regular);

            label3.Text = "프로그램 시작 중...";
            label3.BackColor = Color.White;
            label3.ForeColor = Color.DimGray;
            label3.Font = new Font("Segoe UI", 8, FontStyle.Regular);
            label3.AutoSize = true;
        }

        protected override void OnLoad(EventArgs e)
        {
            base.OnLoad(e);
            if (DesignTimeHelper.IsDesignMode(this))
            {
                return;
            }

            if (_autoClose)
            {
                _timer.Start();
            }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            if (_timer != null)
            {
                _timer.Dispose();
                _timer = null;
            }

            base.OnFormClosed(e);
        }
    }
}