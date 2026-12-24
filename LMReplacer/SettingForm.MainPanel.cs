using System;
using System.Linq;
using System.Windows.Forms;

namespace LMReplacer
{
    public partial class SettingForm
    {
        private bool _updatingMainPanelButtons;

        internal void RefreshMainPanelButtonSettings(MainPanelSettings settings)
        {
            _mainPanelSettings = settings;
            LoadMainPanelLayoutSettingsIntoControls(settings);
        }

        private void InitializeMainPanelButtonControls()
        {
            foreach (ComboBox combo in new[] { cmbPositionAuto, cmbPositionRed, cmbPositionGreen,
                cmbPositionBlue, cmbPositionOCR, cmbPositionSTT })
            {
                combo.DropDownStyle = ComboBoxStyle.DropDownList;
                combo.Items.Clear();
                combo.Items.AddRange(new object[] { "버튼 사용 않음", "mainpanel 버튼 생성" });
                combo.SelectedIndex = 1;
            }
            BindMainPanelVisibility(cmbPositionAuto, checkBoxAutoSelect);
            BindMainPanelVisibility(cmbPositionOCR, checkBoxOCR);
            BindMainPanelVisibility(cmbPositionSTT, checkBoxSTT);
            foreach (ComboBox combo in new[] { cmbPositionRed, cmbPositionGreen, cmbPositionBlue })
            {
                combo.SelectedIndexChanged += (s, e) =>
                {
                    if (_updatingMainPanelButtons) return;
                    _updatingMainPanelButtons = true;
                    checkBoxRGB.Checked = new[] { cmbPositionRed, cmbPositionGreen, cmbPositionBlue }
                        .Any(item => item.SelectedIndex == 1);
                    _updatingMainPanelButtons = false;
                };
            }
            checkBoxRGB.CheckedChanged += (s, e) =>
            {
                if (_updatingMainPanelButtons) return;
                _updatingMainPanelButtons = true;
                foreach (ComboBox combo in new[] { cmbPositionRed, cmbPositionGreen, cmbPositionBlue })
                    combo.SelectedIndex = checkBoxRGB.Checked ? 1 : 0;
                _updatingMainPanelButtons = false;
            };
        }

        private static void BindMainPanelVisibility(ComboBox combo, CheckBox check)
        {
            combo.SelectedIndexChanged += (s, e) => check.Checked = combo.SelectedIndex == 1;
            check.CheckedChanged += (s, e) => combo.SelectedIndex = check.Checked ? 1 : 0;
        }

        private void LoadMainPanelButtonControls(MainPanelSettings settings)
        {
            _updatingMainPanelButtons = true;
            try
            {
                cbxRedOverlayUse.Checked = settings.CaptureOverlayRedEnabled;
                cbxGreenOverlayUse.Checked = settings.CaptureOverlayGreenEnabled;
                cbxBlueOverlayUse.Checked = settings.CaptureOverlayBlueEnabled;
                cmbPositionAuto.SelectedIndex = MainPanelSettings.ResolveVisibility(settings.ShowAutoSelect) ? 1 : 0;
                cmbPositionOCR.SelectedIndex = MainPanelSettings.ResolveVisibility(settings.ShowOcr) ? 1 : 0;
                cmbPositionSTT.SelectedIndex = MainPanelSettings.ResolveVisibility(settings.ShowStt) ? 1 : 0;
                cmbPositionRed.SelectedIndex = settings.IsColorButtonVisible(CaptureOverlayColor.Red) ? 1 : 0;
                cmbPositionGreen.SelectedIndex = settings.IsColorButtonVisible(CaptureOverlayColor.Green) ? 1 : 0;
                cmbPositionBlue.SelectedIndex = settings.IsColorButtonVisible(CaptureOverlayColor.Blue) ? 1 : 0;
                checkBoxRGB.Checked = settings.IsColorButtonVisible(CaptureOverlayColor.Red)
                    || settings.IsColorButtonVisible(CaptureOverlayColor.Green)
                    || settings.IsColorButtonVisible(CaptureOverlayColor.Blue);
            }
            finally { _updatingMainPanelButtons = false; }
        }

        private void SaveMainPanelButtonControls(MainPanelSettings settings)
        {
            settings.CaptureOverlayRedEnabled = cbxRedOverlayUse.Checked;
            settings.CaptureOverlayGreenEnabled = cbxGreenOverlayUse.Checked;
            settings.CaptureOverlayBlueEnabled = cbxBlueOverlayUse.Checked;
            settings.ShowRed = cmbPositionRed.SelectedIndex == 1;
            settings.ShowGreen = cmbPositionGreen.SelectedIndex == 1;
            settings.ShowBlue = cmbPositionBlue.SelectedIndex == 1;
        }

        private bool IsVisibleMainPanelPrompt(PromptItem prompt)
        {
            if (_mainPanelSettings == null || prompt == null) return false;
            return MainPanelSettings.NormalizeManualPromptIds(_mainPanelSettings.ManualPromptIds,
                _mainPanelSettings.ManualPromptId, _mainPanelSettings.LastPromptId,
                MainPanelSettings.NormalizeManualPromptCount(_mainPanelSettings.ManualPromptCount))
                .Contains(prompt.Id.ToString(), StringComparer.OrdinalIgnoreCase);
        }

        private void RefreshMainPanelPromptLabels()
        {
            if (lbPrompts.DataSource != null)
                ((CurrencyManager)lbPrompts.BindingContext[lbPrompts.DataSource]).Refresh();
        }
    }
}
