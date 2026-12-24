using System;
using System.Collections.Generic;
using System.Threading.Tasks;
using System.Text;
using System.IO;
using System.Linq;
using System.Globalization;
using System.Drawing;
using System.Windows.Forms;
using System.Diagnostics;
using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
namespace LMReplacer
{
    public partial class SettingForm : Form
    {
        private readonly Form1 _mainFormInstance;
        private Label lblCreator;
        public event EventHandler ServerSettingsSaved;
        public event EventHandler PromptSettingsSaved;
        public event EventHandler SttSettingsSaved;
        private bool _isLoading = true;
        private bool _updatingTaskbarPinCheck;
        private int _buildDateRefreshRequestId;
        private SettingsService _service;
        private readonly PromptShareStateTransition _promptShareStateTransition;
        private readonly SttSettingsService _sttSettingsService = new SttSettingsService();
        private readonly MainPanelSettingsService _mainPanelSettingsService = new MainPanelSettingsService();
        private SttSettings _sttSettings;
        private MainPanelSettings _mainPanelSettings;
        private List<PromptItem> _prompts;
        private PromptItem _currentItem;
        private string _previousPrompt = string.Empty;
        // [New] Tool Data
        private List<ToolItem> _tools;
        private ToolItem _currentTool;
        private CheckBox _chkToolActive;
        private Label _lblToolValidation;
        private const string FollowingActionNoneLabel = "none";
        private const string FollowingActionAiLabel = "AI 선택";
        private const string AutoPromptListPrefix = "자동_";
        private bool _updatingFollowingActionControls;
        private bool _isFollowingActionNewMode;
        private enum HotkeyTarget
        {
            Prompt,
            PostActionShortcut,
            Stt,
            AutoRun,
            OcrRed,
            OcrGreen,
            OcrBlue,
            OcrRoi
        }

        private sealed class FollowingActionComboItem
        {
            public FollowingActionComboItem(
                string label,
                Guid? presetId = null,
                bool isNone = false,
                bool isAi = false,
                PromptActionType? builtInActionType = null)
            {
                Label = label;
                PresetId = presetId;
                IsNone = isNone;
                IsAi = isAi;
                BuiltInActionType = builtInActionType;
            }

            public string Label { get; private set; }
            public Guid? PresetId { get; private set; }
            public bool IsNone { get; private set; }
            public bool IsAi { get; private set; }
            public PromptActionType? BuiltInActionType { get; private set; }

            public override string ToString()
            {
                return Label;
            }
        }

        private sealed class ZOrderComboItem
        {
            public ZOrderComboItem(string label, PopupZOrderMode mode)
            {
                Label = label;
                Mode = mode;
            }

            public string Label { get; private set; }
            public PopupZOrderMode Mode { get; private set; }

            public override string ToString()
            {
                return Label;
            }
        }

        private static readonly ZOrderComboItem[] ZOrderComboItems =
        {
            new ZOrderComboItem("한 번만 가장 위에", PopupZOrderMode.TopOnce),
            new ZOrderComboItem("항상 위에 켜짐", PopupZOrderMode.AlwaysOnTop),
            new ZOrderComboItem("바로 뒤로 이동", PopupZOrderMode.BehindActive),
            new ZOrderComboItem("항상 위에 꺼짐", PopupZOrderMode.AlwaysOff)
        };

        private static readonly HotkeyTarget[] BuiltinHotkeyTargets =
        {
            HotkeyTarget.Stt,
            HotkeyTarget.AutoRun,
            HotkeyTarget.OcrRed,
            HotkeyTarget.OcrGreen,
            HotkeyTarget.OcrBlue,
            HotkeyTarget.OcrRoi
        };

        // [New] Hotkey Recording State
        private HotkeyTarget? _recordingHotkeyTarget;
        private bool _registeredHotkeysSuspendedForRecording;
        private Keys _tempPromptKey = Keys.None;
        private uint _tempPromptModifiers = 0;
        private Keys _tempPostActionKey = Keys.None;
        private uint _tempPostActionModifiers = 0;
        private Keys _tempSttKey = Keys.None;
        private uint _tempSttModifiers = 0;
        private Keys _tempAutoRunKey = Keys.None;
        private uint _tempAutoRunModifiers = 0;
        private Keys _tempOcrKey = Keys.None;
        private uint _tempOcrModifiers = 0;
        private Keys _tempOcrGreenKey = Keys.None;
        private uint _tempOcrGreenModifiers = 0;
        private Keys _tempOcrBlueKey = Keys.None;
        private uint _tempOcrBlueModifiers = 0;
        private Keys _tempOcrRoiKey = Keys.None;
        private uint _tempOcrRoiModifiers = 0;
        private readonly ErrorProvider _hotkeyErrorProvider;
        private readonly ToolTip _hotkeyWarningToolTip;
        public SettingForm() : this(null) { }
        public SettingForm(Form1 mainForm)
        {
            InitializeComponent();
            if (components == null)
            {
                components = new System.ComponentModel.Container();
            }

            _hotkeyErrorProvider = new ErrorProvider(components);
            _hotkeyWarningToolTip = new ToolTip(components);
            if (DesignTimeHelper.IsDesignMode(this))
            {
                return;
            }

            ConfigureToolActivationControl();
            ConfigurePromptListDisplay();
            if (btnAutoSelectPrompt != null)
            {
                btnAutoSelectPrompt.Click += btnAutoSelectPrompt_Click;
            }
            _mainFormInstance = mainForm;
            _service = SettingsService.Instance;
            InitializeSystemPromptControls();
            _promptShareStateTransition = new PromptShareStateTransition(
                prompts => _service.SavePrompts(prompts),
                UpdateShareButtonsState,
                url =>
                {
                    Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
                },
                (category, message) => LoggingService.AppendToLog(category, message));
            _hotkeyErrorProvider.ContainerControl = this;
            _hotkeyErrorProvider.BlinkStyle = ErrorBlinkStyle.NeverBlink;
            _hotkeyWarningToolTip.IsBalloon = true;
            _hotkeyWarningToolTip.ToolTipIcon = ToolTipIcon.Warning;
            ConfigureZOrderControls();
            checkBoxToolNone.Checked = true;
            checkBoxToolNone.CheckedChanged += (s, e) => UpdateToolNoneUiState();
            UpdateToolNoneUiState();
            ConfigureCaptureOverlayThicknessControl();
            InitializeMainPanelButtonControls();
            ConfigureRegexTagPreviewLabels();
            if (_mainFormInstance != null && _mainFormInstance.AppIcon != null)
            {
                this.Icon = _mainFormInstance.AppIcon;
            }
            txtRemovalRegex.TextChanged += (s, e) => UpdateRegexTagPreviewLabels();
            txtExtractionRegex.TextChanged += (s, e) => UpdateRegexTagPreviewLabels();
            UpdateRegexTagPreviewLabels();
            txtUserId.TextChanged += (s, e) => UpdateShareButtonsState();
            // [New] Hotkey Recording Event Hooks
            btnRecordHotkey.Click += (s, e) => HandleHotkeyButtonClick(HotkeyTarget.Prompt);
            button4.Click += (s, e) => HandleHotkeyButtonClick(HotkeyTarget.PostActionShortcut);
            button6.Click += btnSaveFollowingActionPreset_Click;
            button7.Click += btnDeleteFollowingActionPreset_Click;
            button8.Click += btnNewFollowingActionPreset_Click;
            button3.Click += btnShowFollowingActionAiPrompt_Click;
            comboBox2.SelectedIndexChanged += comboBox2_SelectedIndexChanged;
            btnRecordOcrGreen.Click += (s, e) => HandleHotkeyButtonClick(HotkeyTarget.OcrGreen);
            button2.Click += (s, e) => HandleHotkeyButtonClick(HotkeyTarget.Stt);
            btnRecordAutoRun.Click += (s, e) => HandleHotkeyButtonClick(HotkeyTarget.AutoRun);
            btnRecordOcrRed.Click += (s, e) => HandleHotkeyButtonClick(HotkeyTarget.OcrRed);
            btnRecordOcrBlue.Click += (s, e) => HandleHotkeyButtonClick(HotkeyTarget.OcrBlue);
            btnRecordOCRROI.Click += (s, e) => HandleHotkeyButtonClick(HotkeyTarget.OcrRoi);
            btnMoveUp.Click += (s, e) => btnMoveUp_Click(s, e);
            btnMoveDown.Click += (s, e) => btnMoveDown_Click(s, e);
            button9.Click += async (s, e) => await HandleManualUpdateAsync();
            chkTaskbarButton.CheckedChanged += chkTaskbarButton_CheckedChanged;
            CaptureOverlayTrackbar.ValueChanged += CaptureOverlayTrackbar_ValueChanged;
            UpdateCaptureOverlayOpacityLabel();
            SetCaptureOverlayThicknessSelection(MainPanelSettings.DefaultCaptureOverlayThickness);
            this.KeyPreview = true;
            this.KeyDown += SettingForm_KeyDown;
        }

        private void ConfigurePromptListDisplay()
        {
            if (lbPrompts == null)
            {
                return;
            }

            lbPrompts.FormattingEnabled = true;
            lbPrompts.Format -= lbPrompts_Format;
            lbPrompts.Format += lbPrompts_Format;
        }

        private void lbPrompts_Format(object sender, ListControlConvertEventArgs e)
        {
            PromptItem prompt = e.ListItem as PromptItem;
            if (prompt != null)
            {
                e.Value = GetPromptListDisplayTitle(prompt);
            }
        }

        private string GetPromptListDisplayTitle(PromptItem prompt)
        {
            if (prompt == null)
            {
                return string.Empty;
            }

            string title = prompt.Title ?? string.Empty;
            bool hasMainPanelPrefix = title.StartsWith("Mainpanel_", StringComparison.Ordinal);
            if (prompt.IsAutoTarget && !hasMainPanelPrefix && !title.StartsWith(AutoPromptListPrefix, StringComparison.Ordinal))
                title = AutoPromptListPrefix + title;
            return IsVisibleMainPanelPrompt(prompt) && !hasMainPanelPrefix
                ? "Mainpanel_" + title : title;
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            ResetAllRecordingStates();
            base.OnFormClosing(e);
        }

        private sealed class SttPromptSelectionItem
        {
            public SttPromptSelectionItem(string id, string label)
            {
                Id = string.IsNullOrWhiteSpace(id) ? MainPanelCoordinator.PromptNoneId : id;
                Label = string.IsNullOrWhiteSpace(label) ? "none" : label;
            }

            public string Id { get; private set; }
            public string Label { get; private set; }

            public override string ToString()
            {
                return Label;
            }
        }

        private void SetCaptureOverlayOpacitySelection(int opacityPercent)
        {
            if (CaptureOverlayTrackbar == null)
            {
                return;
            }

            CaptureOverlayTrackbar.Value = NormalizeOpacityPercent(opacityPercent);
            UpdateCaptureOverlayOpacityLabel();
        }

        private int GetSelectedCaptureOverlayOpacity()
        {
            return CaptureOverlayTrackbar == null
                ? 100
                : NormalizeOpacityPercent(CaptureOverlayTrackbar.Value);
        }

        private static int NormalizeOpacityPercent(int opacityPercent)
        {
            int clamped = Math.Max(0, Math.Min(100, opacityPercent));
            return (int)(Math.Round(clamped / 10d, MidpointRounding.AwayFromZero) * 10);
        }

        private void CaptureOverlayTrackbar_ValueChanged(object sender, EventArgs e)
        {
            UpdateCaptureOverlayOpacityLabel();
        }

        private void UpdateCaptureOverlayOpacityLabel()
        {
            if (LblCaptureOverlayOpacity == null)
            {
                return;
            }

            LblCaptureOverlayOpacity.Text = GetSelectedCaptureOverlayOpacity() + "%";
        }

        private void ConfigureCaptureOverlayThicknessControl()
        {
            if (CaptureOverlayThickness == null)
            {
                return;
            }

            CaptureOverlayThickness.DecimalPlaces = 0;
            CaptureOverlayThickness.Increment = 1;
            CaptureOverlayThickness.Minimum = MainPanelSettings.MinimumCaptureOverlayThickness;
            CaptureOverlayThickness.Maximum = MainPanelSettings.MaximumCaptureOverlayThickness;
        }

        private void SetCaptureOverlayThicknessSelection(int thickness)
        {
            if (CaptureOverlayThickness == null)
            {
                return;
            }

            CaptureOverlayThickness.Value = MainPanelSettings.NormalizeCaptureOverlayThickness(thickness);
        }

        private int GetSelectedCaptureOverlayThickness()
        {
            return CaptureOverlayThickness == null
                ? MainPanelSettings.DefaultCaptureOverlayThickness
                : MainPanelSettings.NormalizeCaptureOverlayThickness((int)CaptureOverlayThickness.Value);
        }

        private decimal ClampPostActionDelay(decimal value)
        {
            if (numericUpDown1 == null)
            {
                return Math.Max(0m, Math.Min(2m, value));
            }

            return Math.Max(numericUpDown1.Minimum, Math.Min(numericUpDown1.Maximum, value));
        }

        private void SetPostActionDelayValue(decimal value)
        {
            if (numericUpDown1 == null)
            {
                return;
            }

            numericUpDown1.Value = ClampPostActionDelay(value);
        }

        private List<FollowingActionPreset> GetCurrentFollowingActionPresets()
        {
            if (_currentItem == null)
            {
                return new List<FollowingActionPreset>();
            }

            if (_currentItem.FollowingActionPresets == null)
            {
                _currentItem.FollowingActionPresets = new List<FollowingActionPreset>();
            }

            return _currentItem.FollowingActionPresets;
        }

        private FollowingActionComboItem GetSelectedFollowingActionComboItem()
        {
            return comboBox2 == null ? null : comboBox2.SelectedItem as FollowingActionComboItem;
        }

        private void ReloadFollowingActionCombo(Guid? selectedPresetId = null, bool selectAi = false)
        {
            if (comboBox2 == null)
            {
                return;
            }

            _isFollowingActionNewMode = false;
            _updatingFollowingActionControls = true;
            try
            {
                comboBox2.BeginUpdate();
                comboBox2.Items.Clear();
                comboBox2.Items.Add(new FollowingActionComboItem(FollowingActionNoneLabel, null, isNone: true));
                comboBox2.Items.Add(new FollowingActionComboItem(FollowingActionAiLabel, null, isAi: true));
                comboBox2.Items.Add(new FollowingActionComboItem("기존 {text} 교체", builtInActionType: PromptActionType.Replace));
                comboBox2.Items.Add(new FollowingActionComboItem("칸 띄우고 추가", builtInActionType: PromptActionType.AppendSpace));
                comboBox2.Items.Add(new FollowingActionComboItem("줄 바꾸고 추가", builtInActionType: PromptActionType.AppendNewline));
                comboBox2.Items.Add(new FollowingActionComboItem("clipboard", builtInActionType: PromptActionType.Clipboard));

                foreach (FollowingActionPreset preset in GetCurrentFollowingActionPresets())
                {
                    if (preset == null)
                    {
                        continue;
                    }

                    comboBox2.Items.Add(new FollowingActionComboItem(
                        string.IsNullOrWhiteSpace(preset.Name) ? "(이름 없음)" : preset.Name,
                        preset.Id));
                }

                FollowingActionComboItem target = null;
                if (selectAi)
                {
                    target = comboBox2.Items.OfType<FollowingActionComboItem>().FirstOrDefault(item => item.IsAi);
                }
                else if (selectedPresetId.HasValue)
                {
                    target = comboBox2.Items.OfType<FollowingActionComboItem>()
                        .FirstOrDefault(item => item.PresetId.HasValue && item.PresetId.Value == selectedPresetId.Value);
                }
                else if (_currentItem != null)
                {
                    target = comboBox2.Items.OfType<FollowingActionComboItem>()
                        .FirstOrDefault(item => item.BuiltInActionType.HasValue && item.BuiltInActionType.Value == _currentItem.ActionType);
                }

                comboBox2.SelectedItem = target ?? comboBox2.Items.OfType<FollowingActionComboItem>().FirstOrDefault(item => item.IsNone);
                comboBox2.EndUpdate();
            }
            finally
            {
                _updatingFollowingActionControls = false;
            }

            ApplyFollowingActionComboSelectionToEditor();
        }

        private void LoadFollowingActionControls(PromptItem item)
        {
            if (item == null)
            {
                ReloadFollowingActionCombo();
                return;
            }

            if (item.FollowingActionPresets == null)
            {
                item.FollowingActionPresets = new List<FollowingActionPreset>();
            }

            ReloadFollowingActionCombo(item.SelectedFollowingActionPresetId, item.UseAiFollowingAction);
        }

        private void ApplyFollowingActionComboSelectionToEditor()
        {
            if (_updatingFollowingActionControls)
            {
                return;
            }

            if (!_isFollowingActionNewMode)
            {
                SetFollowingActionEditorEnabled(false);
            }

            checkBoxPopupSkip.Checked = false;
            FollowingActionComboItem selected = GetSelectedFollowingActionComboItem();
            bool aiMode = selected != null && selected.IsAi;
            bool noneMode = selected == null || selected.IsNone;
            bool builtInAction = selected != null && selected.BuiltInActionType.HasValue;
            bool existingPreset = selected != null && selected.PresetId.HasValue;

            SetFollowingActionEditorEnabled(_isFollowingActionNewMode || existingPreset);
            if (button7 != null)
            {
                button7.Enabled = existingPreset && !_isFollowingActionNewMode;
            }
            if (button6 != null)
            {
                button6.Enabled = _isFollowingActionNewMode || existingPreset;
            }

            if (builtInAction)
            {
                if (textBox5 != null) textBox5.Text = "";
                if (textBox6 != null) textBox6.Text = "";
                cmbActionType.SelectedValue = selected.BuiltInActionType.Value;
                SetPostActionDelayValue(0m);
                _tempPostActionKey = Keys.None;
                _tempPostActionModifiers = 0;
                UpdateHotkeyLabel(label32, _tempPostActionKey, _tempPostActionModifiers);
                UpdateButtonTexts();
                return;
            }

            if (aiMode || noneMode)
            {
                if (textBox5 != null) textBox5.Text = "";
                if (textBox6 != null) textBox6.Text = "";
                cmbActionType.SelectedValue = PromptActionType.None;
                SetPostActionDelayValue(0m);
                _tempPostActionKey = Keys.None;
                _tempPostActionModifiers = 0;
                UpdateHotkeyLabel(label32, _tempPostActionKey, _tempPostActionModifiers);
                UpdateButtonTexts();
                return;
            }

            FollowingActionPreset preset = existingPreset
                ? GetCurrentFollowingActionPresets().FirstOrDefault(candidate => candidate.Id == selected.PresetId.Value)
                : null;

            if (preset != null)
            {
                checkBoxPopupSkip.Checked = preset.PopupSkip;
                if (textBox5 != null) textBox5.Text = preset.Name ?? "";
                if (textBox6 != null) textBox6.Text = preset.Description ?? "";
                cmbActionType.SelectedValue = preset.ActionType;
                SetPostActionDelayValue(preset.PostActionDelaySeconds);
                _tempPostActionKey = preset.PostActionHotkey;
                _tempPostActionModifiers = preset.PostActionHotkeyModifiers;
            }
            else
            {
                if (textBox5 != null) textBox5.Text = "";
                if (textBox6 != null) textBox6.Text = "";
                if (_currentItem != null)
                {
                    cmbActionType.SelectedValue = _currentItem.ActionType;
                    SetPostActionDelayValue(_currentItem.PostActionDelaySeconds);
                    _tempPostActionKey = _currentItem.PostActionHotkey;
                    _tempPostActionModifiers = _currentItem.PostActionHotkeyModifiers;
                }
            }

            UpdateHotkeyLabel(label32, _tempPostActionKey, _tempPostActionModifiers);
            UpdateButtonTexts();
        }

        private void SetFollowingActionEditorEnabled(bool enabled)
        {
            if (textBox5 != null) textBox5.Enabled = enabled;
            if (textBox6 != null) textBox6.Enabled = enabled;
            if (cmbActionType != null) cmbActionType.Enabled = enabled;
            if (button4 != null) button4.Enabled = enabled;
            if (numericUpDown1 != null) numericUpDown1.Enabled = enabled;
            checkBoxPopupSkip.Enabled = enabled;
        }

        private void ApplyFollowingActionSelectionToCurrentItem()
        {
            if (_currentItem == null)
            {
                return;
            }

            FollowingActionComboItem selected = GetSelectedFollowingActionComboItem();
            if (selected != null && selected.IsAi)
            {
                _currentItem.UseAiFollowingAction = true;
                _currentItem.SelectedFollowingActionPresetId = null;
                return;
            }

            _currentItem.UseAiFollowingAction = false;
            if (selected != null && selected.BuiltInActionType.HasValue)
            {
                _currentItem.SelectedFollowingActionPresetId = null;
                _currentItem.ActionType = selected.BuiltInActionType.Value;
                _currentItem.PostActionDelaySeconds = 0m;
                _currentItem.PostActionHotkey = Keys.None;
                _currentItem.PostActionHotkeyModifiers = 0;
                return;
            }

            _currentItem.SelectedFollowingActionPresetId = selected != null && selected.PresetId.HasValue
                ? selected.PresetId
                : null;
        }

        private FollowingActionPreset ReadFollowingActionPresetFromControls(Guid? existingId = null)
        {
            return new FollowingActionPreset
            {
                Id = existingId ?? Guid.NewGuid(),
                PopupSkip = checkBoxPopupSkip.Checked,
                Name = textBox5 == null ? "" : (textBox5.Text ?? "").Trim(),
                Description = textBox6 == null ? "" : (textBox6.Text ?? "").Trim(),
                ActionType = cmbActionType.SelectedValue != null ? (PromptActionType)cmbActionType.SelectedValue : PromptActionType.Replace,
                PostActionDelaySeconds = numericUpDown1 == null ? 0m : ClampPostActionDelay(numericUpDown1.Value),
                PostActionHotkey = _tempPostActionKey,
                PostActionHotkeyModifiers = _tempPostActionModifiers
            };
        }

        private bool PersistFollowingActionPresetChanges()
        {
            if (_currentItem == null)
            {
                return false;
            }

            if (_prompts != null && _prompts.Any(prompt => prompt.Id == _currentItem.Id))
            {
                _service.SavePrompts(_prompts);
                PromptSettingsSaved?.Invoke(this, EventArgs.Empty);
                return true;
            }

            return false;
        }

        private void comboBox2_SelectedIndexChanged(object sender, EventArgs e)
        {
            if (!_updatingFollowingActionControls)
            {
                _isFollowingActionNewMode = false;
            }

            ApplyFollowingActionComboSelectionToEditor();
        }

        private void btnNewFollowingActionPreset_Click(object sender, EventArgs e)
        {
            if (_currentItem == null)
            {
                _currentItem = new PromptItem();
            }

            _isFollowingActionNewMode = true;
            checkBoxPopupSkip.Checked = false;
            if (comboBox2 != null)
            {
                _updatingFollowingActionControls = true;
                try
                {
                    FollowingActionComboItem noneItem = comboBox2.Items.OfType<FollowingActionComboItem>().FirstOrDefault(item => item.IsNone);
                    if (noneItem != null)
                    {
                        comboBox2.SelectedItem = noneItem;
                    }
                }
                finally
                {
                    _updatingFollowingActionControls = false;
                }
            }

            if (textBox5 != null) textBox5.Text = "";
            if (textBox6 != null) textBox6.Text = "";
            cmbActionType.SelectedValue = PromptActionType.Replace;
            SetPostActionDelayValue(0m);
            _tempPostActionKey = Keys.None;
            _tempPostActionModifiers = 0;
            UpdateHotkeyLabel(label32, _tempPostActionKey, _tempPostActionModifiers);
            SetFollowingActionEditorEnabled(true);
            if (button6 != null) button6.Enabled = true;
            if (button7 != null) button7.Enabled = false;
            UpdateButtonTexts();
            if (textBox5 != null)
            {
                textBox5.Focus();
            }
        }

        private void btnSaveFollowingActionPreset_Click(object sender, EventArgs e)
        {
            if (!TryApplyFollowingActionPresetEdits(updateExecutionSelection: false)) return;
            if (!PersistFollowingActionPresetChanges())
                SaveCurrentPrompt(showSuccessMessage: false, syncLastRun: false);
        }

        private bool TryApplyFollowingActionPresetEdits(bool updateExecutionSelection = true)
        {
            if (_currentItem == null)
            {
                _currentItem = new PromptItem();
            }

            FollowingActionComboItem selected = GetSelectedFollowingActionComboItem();
            Guid? existingId = !_isFollowingActionNewMode && selected != null && selected.PresetId.HasValue ? selected.PresetId : null;
            FollowingActionPreset edited = ReadFollowingActionPresetFromControls(existingId);
            if (string.IsNullOrWhiteSpace(edited.Name))
            {
                DiagnosticMessageBox.Show("후속 액션 프리셋 이름을 입력하세요.", "알림", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return false;
            }

            List<FollowingActionPreset> presets = GetCurrentFollowingActionPresets();
            bool duplicateName = presets.Any(preset =>
                preset != null &&
                preset.Id != edited.Id &&
                string.Equals((preset.Name ?? "").Trim(), edited.Name, StringComparison.OrdinalIgnoreCase));
            if (duplicateName)
            {
                DiagnosticMessageBox.Show("같은 이름의 후속 액션 프리셋이 이미 있습니다.", "알림", MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return false;
            }

            int existingIndex = presets.FindIndex(preset => preset != null && preset.Id == edited.Id);
            if (existingIndex >= 0)
            {
                presets[existingIndex] = edited;
            }
            else
            {
                presets.Add(edited);
            }

            // Candidate Save edits the preset; prompt Save explicitly changes the execution choice.
            if (updateExecutionSelection)
            {
                _currentItem.UseAiFollowingAction = false;
                _currentItem.SelectedFollowingActionPresetId = edited.Id;
            }
            if (!_currentItem.UseAiFollowingAction && _currentItem.SelectedFollowingActionPresetId == edited.Id)
            {
                _currentItem.ActionType = edited.ActionType;
                _currentItem.PostActionDelaySeconds = edited.PostActionDelaySeconds;
                _currentItem.PostActionHotkey = edited.PostActionHotkey;
                _currentItem.PostActionHotkeyModifiers = edited.PostActionHotkeyModifiers;
            }

            _isFollowingActionNewMode = false;
            ReloadFollowingActionCombo(_currentItem.SelectedFollowingActionPresetId, _currentItem.UseAiFollowingAction);
            return true;
        }

        private void btnDeleteFollowingActionPreset_Click(object sender, EventArgs e)
        {
            FollowingActionComboItem selected = GetSelectedFollowingActionComboItem();
            if (_currentItem == null || selected == null || !selected.PresetId.HasValue)
            {
                return;
            }

            FollowingActionPreset preset = GetCurrentFollowingActionPresets().FirstOrDefault(candidate => candidate.Id == selected.PresetId.Value);
            if (preset == null)
            {
                return;
            }

            if (DiagnosticMessageBox.Show($"'{preset.Name}' 후속 액션 프리셋을 삭제하시겠습니까?", "확인", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            GetCurrentFollowingActionPresets().Remove(preset);
            if (_currentItem.SelectedFollowingActionPresetId == preset.Id)
            {
                _currentItem.SelectedFollowingActionPresetId = null;
            }
            _currentItem.UseAiFollowingAction = false;

            PersistFollowingActionPresetChanges();
            ReloadFollowingActionCombo();
        }

        private void btnShowFollowingActionAiPrompt_Click(object sender, EventArgs e)
        {
            PromptItem savedPrompt = LoadSavedCurrentPromptForPreview();
            if (savedPrompt == null)
            {
                DiagnosticMessageBox.Show("저장된 프롬프트를 찾을 수 없습니다. 먼저 프롬프트를 저장해 주세요.", "AI 선택 프롬프트 확인", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            if (savedPrompt.FollowingActionPresets == null || !savedPrompt.FollowingActionPresets.Any(preset => preset != null && !string.IsNullOrWhiteSpace(preset.Name)))
            {
                DiagnosticMessageBox.Show("저장된 후속 액션 프리셋이 없습니다. 프리셋을 저장한 뒤 다시 확인해 주세요.", "AI 선택 프롬프트 확인", MessageBoxButtons.OK, MessageBoxIcon.Information);
                return;
            }

            string promptPreview = PromptExecutionService.BuildFollowingActionSelectionPreviewPrompt(
                savedPrompt,
                "{text 실행 시 선택 텍스트. 선택 텍스트가 없으면 빈 값}",
                "{main 프롬프트 실행 결과}");

            ShowReadOnlyTextDialog("AI 선택 프롬프트 확인", promptPreview);
        }

        private PromptItem LoadSavedCurrentPromptForPreview()
        {
            if (_currentItem == null)
            {
                return null;
            }

            return _service.LoadSavedPromptForPreview(_currentItem.Id);
        }

        private void ShowReadOnlyTextDialog(string title, string text)
        {
            using (Form dialog = new Form())
            using (TextBox textBox = new TextBox())
            {
                dialog.Text = title;
                dialog.StartPosition = FormStartPosition.CenterParent;
                dialog.Size = new Size(900, 650);
                dialog.MinimizeBox = false;
                dialog.MaximizeBox = true;

                textBox.Dock = DockStyle.Fill;
                textBox.Multiline = true;
                textBox.ReadOnly = true;
                textBox.ScrollBars = ScrollBars.Both;
                textBox.WordWrap = false;
                textBox.Font = new Font("Consolas", 10f, FontStyle.Regular, GraphicsUnit.Point);
                textBox.Text = text ?? string.Empty;

                dialog.Controls.Add(textBox);
                dialog.ShowDialog(this);
            }
        }

        private void LoadSttSettingsIntoControls()
        {
            if (txtSttOptions == null)
            {
                return;
            }

            _sttSettings = _sttSettingsService.Load() ?? new SttSettings();
            _mainPanelSettings = _mainPanelSettingsService.Load() ?? new MainPanelSettings();
            txtSttServerAddress.Text = (_sttSettings.WebSocketUrl ?? string.Empty).Trim();
            txtSttOptions.Text = SttTranscriptionOptions.NormalizeLineEndings(
                SttTranscriptionOptions.GetEffectiveText(_sttSettings.TranscriptionOptionsText));
            ReloadSttPromptOptions(_sttSettings.AutorunPromptId);
            SetCaptureOverlayOpacitySelection(_mainPanelSettings.CaptureOverlayOpacityPercent);
            SetCaptureOverlayThicknessSelection(_mainPanelSettings.CaptureOverlayThickness);
            LoadMainPanelLayoutSettingsIntoControls(_mainPanelSettings);
        }

        private void LoadMainPanelLayoutSettingsIntoControls(MainPanelSettings settings)
        {
            if (settings == null || checkBoxAutoSelect == null || numericUpDownManual == null)
            {
                return;
            }

            checkBoxAutoSelect.Checked = MainPanelSettings.ResolveVisibility(settings.ShowAutoSelect);
            SetManualPromptCountControl(settings.ManualPromptCount);
            checkBoxRGB.Checked = MainPanelSettings.ResolveVisibility(settings.ShowRgb);
            checkBoxOCR.Checked = MainPanelSettings.ResolveVisibility(settings.ShowOcr);
            checkBoxSTT.Checked = MainPanelSettings.ResolveVisibility(settings.ShowStt);
            LoadMainPanelButtonControls(settings);
            RefreshMainPanelPromptLabels();
        }

        private void SaveMainPanelLayoutSettingsFromControls(MainPanelSettings settings)
        {
            if (settings == null || checkBoxAutoSelect == null || numericUpDownManual == null)
            {
                return;
            }

            settings.ShowAutoSelect = checkBoxAutoSelect.Checked;
            settings.ManualPromptCount = (int)numericUpDownManual.Value;
            settings.ShowRgb = checkBoxRGB.Checked;
            settings.ShowOcr = checkBoxOCR.Checked;
            settings.ShowStt = checkBoxSTT.Checked;
            SaveMainPanelButtonControls(settings);
        }

        private void SetManualPromptCountControl(int? count)
        {
            if (numericUpDownManual == null)
            {
                return;
            }

            numericUpDownManual.Minimum = MainPanelSettings.MinimumManualPromptCount;
            numericUpDownManual.Maximum = MainPanelSettings.MaximumManualPromptCount;
            numericUpDownManual.Value = MainPanelSettings.NormalizeManualPromptCount(count);
        }

        private void ReloadSttPromptOptions(string selectedPromptId = null)
        {
            if (cmbSttAutorunPrompts == null)
            {
                return;
            }

            string targetPromptId = selectedPromptId;
            if (string.IsNullOrWhiteSpace(targetPromptId) && cmbSttAutorunPrompts.SelectedItem is SttPromptSelectionItem selectedItem)
            {
                targetPromptId = selectedItem.Id;
            }

            cmbSttAutorunPrompts.BeginUpdate();
            try
            {
                cmbSttAutorunPrompts.Items.Clear();
                cmbSttAutorunPrompts.Items.Add(new SttPromptSelectionItem(MainPanelCoordinator.PromptNoneId, "none"));

                foreach (PromptItem promptItem in (_prompts ?? Enumerable.Empty<PromptItem>()).OrderBy(item => item.Title))
                {
                    cmbSttAutorunPrompts.Items.Add(new SttPromptSelectionItem(promptItem.Id.ToString(), promptItem.Title));
                }

                SttPromptSelectionItem matchedItem = cmbSttAutorunPrompts.Items
                    .OfType<SttPromptSelectionItem>()
                    .FirstOrDefault(item => string.Equals(item.Id, targetPromptId, StringComparison.OrdinalIgnoreCase));

                cmbSttAutorunPrompts.SelectedItem = matchedItem ?? cmbSttAutorunPrompts.Items.OfType<SttPromptSelectionItem>().FirstOrDefault();
            }
            finally
            {
                cmbSttAutorunPrompts.EndUpdate();
            }
        }

        private void SaveSttSettings()
        {
            SttPromptSelectionItem selectedPrompt = cmbSttAutorunPrompts == null
                ? null
                : cmbSttAutorunPrompts.SelectedItem as SttPromptSelectionItem;
            SttSettings sttSettingsToSave = _sttSettingsService.Load() ?? new SttSettings();
            sttSettingsToSave.TranscriptionOptionsText = SttTranscriptionOptions.NormalizeLineEndings(txtSttOptions.Text);
            sttSettingsToSave.WebSocketUrl = (txtSttServerAddress.Text ?? string.Empty).Trim();
            sttSettingsToSave.AutorunPromptId = selectedPrompt == null ? MainPanelCoordinator.PromptNoneId : selectedPrompt.Id;
            _sttSettingsService.Save(sttSettingsToSave);
            _sttSettings = sttSettingsToSave;

            MainPanelSettings mainPanelSettingsToSave = _mainPanelSettingsService.Load() ?? new MainPanelSettings();
            mainPanelSettingsToSave.CaptureOverlayOpacityPercent = GetSelectedCaptureOverlayOpacity();
            mainPanelSettingsToSave.CaptureOverlayThickness = GetSelectedCaptureOverlayThickness();
            SaveMainPanelLayoutSettingsFromControls(mainPanelSettingsToSave);
            _mainPanelSettingsService.Save(mainPanelSettingsToSave);
            _mainPanelSettings = mainPanelSettingsToSave;

            SttSettingsSaved?.Invoke(this, EventArgs.Empty);
            RefreshMainPanelPromptLabels();
        }

        private void ResetSttSettingsControls(SttSettings defaultSettings = null, MainPanelSettings defaultMainPanelSettings = null)
        {
            if (defaultSettings == null || defaultMainPanelSettings == null)
            {
                var result = DefaultSettingsProvider.Instance.GetLastResultOrLocal();
                if (defaultSettings == null)
                {
                    defaultSettings = DefaultSettingsProvider.Instance.CreateSttSettings(result.Bundle);
                }

                if (defaultMainPanelSettings == null)
                {
                    defaultMainPanelSettings = DefaultSettingsProvider.Instance.CreateMainPanelSettings(result.Bundle);
                }
            }

            txtSttServerAddress.Text = defaultSettings.WebSocketUrl;
            txtSttOptions.Text = SttTranscriptionOptions.NormalizeLineEndings(SttTranscriptionOptions.GetEffectiveText(defaultSettings.TranscriptionOptionsText));
            ReloadSttPromptOptions(defaultSettings.AutorunPromptId);
            SetCaptureOverlayOpacitySelection(defaultMainPanelSettings.CaptureOverlayOpacityPercent);
            SetCaptureOverlayThicknessSelection(defaultMainPanelSettings.CaptureOverlayThickness);
            LoadMainPanelLayoutSettingsIntoControls(defaultMainPanelSettings);
        }

        public void SelectSttTab()
        {
            if (tabPage2 != null)
            {
                tabControl1.SelectedTab = tabPage2;
                ActiveControl = txtSttServerAddress;
            }
        }

        public void SelectFirstTab()
        {
            if (tabControl1.TabPages.Count > 0)
            {
                tabControl1.SelectedIndex = 0;
            }
        }

        internal bool SelectPrompt(Guid promptId)
        {
            if (promptId == Guid.Empty) return false;
            PromptItem prompt = _prompts?.FirstOrDefault(item => item.Id == promptId);
            if (prompt == null) return false;
            SelectFirstTab();
            lbPrompts.SelectedItem = prompt;
            return true;
        }

        private void SettingForm_Load(object sender, EventArgs e)
        {
            if (DesignTimeHelper.IsDesignMode(this))
            {
                return;
            }

            var ocrActionTypes = new[]
            {
                new { Text = "기존 {text} 교체", Value = PromptActionType.Replace },
                new { Text = "칸 띄우고 추가", Value = PromptActionType.AppendSpace },
                new { Text = "줄 바꾸고 추가", Value = PromptActionType.AppendNewline },
                new { Text = "clipboard", Value = PromptActionType.Clipboard }
            };
            var followingActionTypes = ocrActionTypes
                .Concat(new[] { new { Text = "none", Value = PromptActionType.None } })
                .ToList();
            cmbOcrActionType.DataSource = ocrActionTypes.ToList();
            cmbOcrActionType.DisplayMember = "Text";
            cmbOcrActionType.ValueMember = "Value";
            cmbActionType.DataSource = followingActionTypes;
            cmbActionType.DisplayMember = "Text";
            cmbActionType.ValueMember = "Value";
            // [New] Department Init
            cmbDepartment.Items.AddRange(new string[] { "일반", "신경계", "복부계", "소아계", "흉부계", "근골격계", "유방계", "비뇨생식계", "인터벤션" });
            cmbDepartment.SelectedIndex = 0;

            cmbEnableThinking.Items.Clear();
            cmbEnableThinking.Items.AddRange(new string[] { "False", "True" });
            cmbSevrviceProvider.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbSevrviceProvider.Items.Clear();
            cmbSevrviceProvider.Items.AddRange(new string[]
            {
                ServerSettings.ProviderVllm,
                ServerSettings.ProviderGroq,
                ServerSettings.ProviderLmStudio
            });

            var serverSettings = _service.LoadServerSettings();
            LoadSystemPromptSettings(serverSettings);
            _prompts = _service.LoadPrompts();
            lbPrompts.DataSource = _prompts;
            lbPrompts.DisplayMember = "Title";
            if (_prompts.Any()) { lbPrompts.SelectedIndex = 0; }
            else { btnNew_Click(null, null); }
            _tools = _service.LoadTools();
            lbTools.DataSource = _tools;
            lbTools.DisplayMember = "Name";
            if (_tools.Any()) { lbTools.SelectedIndex = 0; }
            else { btnNewTool_Click(null, null); }
            txtBaseUrl.Text = serverSettings.BaseUrl;
            txtModelName.Text = serverSettings.ModelName;
            cmbSevrviceProvider.SelectedItem = ServerSettings.NormalizeServiceProvider(serverSettings.ServiceProvider);
            txtApiKey.Text = serverSettings.ApiKey;

            txtRemovalRegex.Text = serverSettings.RemovalRegex;
            txtExtractionRegex.Text = serverSettings.ExtractionRegex;
            chkLogPayloads.Checked = serverSettings.LogPayloads;
            cmbOcrActionType.SelectedValue = serverSettings.OcrActionType;
            txtUserId.Text = serverSettings.UserId;
            txtPromptHubUrl.Text = serverSettings.PromptHubUrl;
            InitializeTaskbarPinControl();
            UpdateBuildDateLabel(null);
            UpdateMaxTokensLabel();
            _ = RefreshBuildDateLabelAsync(serverSettings.PromptHubUrl);
            numTemperature.Value = (decimal)serverSettings.Temperature;
            defaultTemperature.Checked = serverSettings.UseModelDefaultTemperature;
            numTemperature.Enabled = !defaultTemperature.Checked;
            defaultTemperature.CheckedChanged += (s, ev) => numTemperature.Enabled = !defaultTemperature.Checked;
            LoadZOrderControls();
            btnLoopOptimzePrompt.Enabled = false;
            btnCopyOptimizePrompt.Visible = true;
            btnCopyOptimizePrompt.Enabled = true;
            // [New] Hotkey Init
            _tempSttKey = serverSettings.SttHotkey;
            _tempSttModifiers = serverSettings.SttModifiers;
            _tempAutoRunKey = serverSettings.AutoRunHotkey;
            _tempAutoRunModifiers = serverSettings.AutoRunModifiers;
            _tempOcrKey = serverSettings.OcrRedHotkey;
            _tempOcrModifiers = serverSettings.OcrRedModifiers;
            _tempOcrGreenKey = serverSettings.OcrGreenHotkey;
            _tempOcrGreenModifiers = serverSettings.OcrGreenModifiers;
            _tempOcrBlueKey = serverSettings.OcrBlueHotkey;
            _tempOcrBlueModifiers = serverSettings.OcrBlueModifiers;
            _tempOcrRoiKey = serverSettings.OcrRoiHotkey;
            _tempOcrRoiModifiers = serverSettings.OcrRoiModifiers;
            UpdateHotkeyLabel(lblOcrHotkeyDisplayGreen, _tempOcrGreenKey, _tempOcrGreenModifiers);
            UpdateHotkeyLabel(lblOcrHotkeyDisplayBlue, _tempOcrBlueKey, _tempOcrBlueModifiers);
            UpdateHotkeyLabel(lblOcrHotkeyDisplayOCRROI, _tempOcrRoiKey, _tempOcrRoiModifiers);
            UpdateHotkeyLabel(label28, _tempSttKey, _tempSttModifiers);
            UpdateHotkeyLabel(lblAutoRunHotkeyDisplay, _tempAutoRunKey, _tempAutoRunModifiers);
            UpdateHotkeyLabel(lblOcrHotkeyDisplayRed, _tempOcrKey, _tempOcrModifiers);
            UpdateButtonTexts();
            // [New] Init AutoRun Checkbox
            try
            {
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Run", false))
                {
                    if (key != null)
                    {
                        object val = key.GetValue("LMReplacer");
                        if (val != null && Program.IsCurrentAutoRunCommand(val.ToString()))
                        {
                            chkAutoRun.Checked = true;
                        }
                    }
                }
            }
            catch (Exception ex) { LoggingService.AppendToLog("AutoRun Setting Read Error", ex.Message); }
            txtApiKey.UseSystemPasswordChar = true;

            // [New] OCR API Init
            textBox1.Text = serverSettings.OcrApiUrl;
            textBox2.Text = serverSettings.OcrModelName;
            textBox3.Text = serverSettings.OcrApiKey;
            textBox4.Text = serverSettings.OcrSystemPrompt;
            textBox3.UseSystemPasswordChar = true;
            checkBox1.Checked = false;
            checkBox1.CheckedChanged += (s, ev) => textBox3.UseSystemPasswordChar = !checkBox1.Checked;
            LoadSttSettingsIntoControls();
            // [New] Add creator label dynamically (if not added in designer)
            // (Replaced by label17 in designer, but keeping placeholder logic if needed)
            if (lblCreator == null && label17 == null)
            {
                lblCreator = new Label();
                lblCreator.AutoSize = true;
                lblCreator.Location = new System.Drawing.Point(txtTitle.Right + 10, txtTitle.Top + 3);
                lblCreator.Name = "lblCreator";
                lblCreator.ForeColor = System.Drawing.Color.Gray;
                this.tabPage1.Controls.Add(lblCreator);
            }

            _isLoading = false;
        }
        private void lbPrompts_SelectedIndexChanged(object sender, EventArgs e)
        {
            _currentItem = lbPrompts.SelectedItem as PromptItem;
            if (_currentItem != null)
            {
                LoadSystemPromptSelection();
                txtTitle.Text = _currentItem.Title;
                txtPrompt.Text = _currentItem.Prompt;
                chkIsAutoTarget.Checked = _currentItem.IsAutoTarget;
                txtDescription.Text = _currentItem.Description ?? string.Empty;
                // [New] Bind Lists -> CSV
                txtArguments.Text = string.Join(", ", _currentItem.Arguments);
                txtKeywords.Text = string.Join(", ", _currentItem.Keywords);
                cmbActionType.SelectedValue = _currentItem.ActionType;

                cmbEnableThinking.SelectedItem = _currentItem.EnableThinking == true ? "True" : "False";

                // [Migration] Individual prompt temperature is now ignored in UI.
                // numTemperature.Value = (decimal)_currentItem.Temperature;
                cmbDepartment.SelectedItem = _currentItem.Department;
                txtTool.Text = string.Join(", ", _currentItem.Tools);
                checkBoxToolNone.Checked = _currentItem.ToolNone;
                UpdateToolNoneUiState();
                UpdateRagStatusLabel();
                UpdateShareButtonsState();
                // [New] Update Hotkey Display Label
                _tempPromptKey = _currentItem.Hotkey;
                _tempPromptModifiers = _currentItem.HotkeyModifiers;
                UpdateHotkeyLabel(lblHotkeyDisplay, _tempPromptKey, _tempPromptModifiers);
                SetPostActionDelayValue(_currentItem.PostActionDelaySeconds);
                _tempPostActionKey = _currentItem.PostActionHotkey;
                _tempPostActionModifiers = _currentItem.PostActionHotkeyModifiers;
                UpdateHotkeyLabel(label32, _tempPostActionKey, _tempPostActionModifiers);
                LoadFollowingActionControls(_currentItem);
                // [New] Update Creator Label
                if (label17 != null)
                {
                    label17.Text = string.IsNullOrEmpty(_currentItem.CreatorId) ? "만든이: " : $"만든이: {_currentItem.CreatorId}";
                }
                else if (lblCreator != null)
                {
                    lblCreator.Text = string.IsNullOrEmpty(_currentItem.CreatorId) ? "" : $"제작: {_currentItem.CreatorId}";
                    lblCreator.Left = txtTitle.Right + 10;
                }
                // [New] Update button texts on selection change
                UpdateButtonTexts();
            }
        }
        private void UpdateShareButtonsState()
        {
            if (_currentItem == null)
            {
                btnShare.Enabled = false;
                btnUnshare.Enabled = false;
                return;
            }
            string currentUserId = txtUserId.Text.Trim();
            bool isOwner = string.IsNullOrEmpty(_currentItem.CreatorId) || _currentItem.CreatorId == currentUserId;
            bool hasUserId = !string.IsNullOrEmpty(currentUserId);
            btnShare.Enabled = isOwner && hasUserId;
            btnUnshare.Enabled = isOwner && hasUserId && _currentItem.IsShared;
        }
        private void btnNew_Click(object sender, EventArgs e)
        {
            _currentItem = new PromptItem();
            LoadSystemPromptSelection();
            txtTitle.Text = "";
            txtPrompt.Text = _currentItem.Prompt;
            chkIsAutoTarget.Checked = _currentItem.IsAutoTarget;
            txtDescription.Text = _currentItem.Description ?? string.Empty;
            // [New] Clear/Default
            txtArguments.Text = "";
            txtKeywords.Text = "";
            cmbActionType.SelectedValue = PromptActionType.Replace;
            cmbEnableThinking.SelectedItem = "False";
            // [Migration] New prompts no longer set per-prompt temperature via UI
            // numTemperature.Value = 0.1m;
            cmbDepartment.SelectedIndex = 0;
            _tempPromptKey = Keys.None;
            _tempPromptModifiers = 0;
            UpdateHotkeyLabel(lblHotkeyDisplay, _tempPromptKey, _tempPromptModifiers);
            SetPostActionDelayValue(0m);
            _tempPostActionKey = Keys.None;
            _tempPostActionModifiers = 0;
            UpdateHotkeyLabel(label32, _tempPostActionKey, _tempPostActionModifiers);
            LoadFollowingActionControls(_currentItem);
            checkBoxToolNone.Checked = true;
            UpdateToolNoneUiState();
            txtTool.Text = "";
            lbPrompts.SelectedItem = null;
            UpdateRagStatusLabel();
            UpdateShareButtonsState();
        }
        private void btnDelete_Click(object sender, EventArgs e)
        {
            if (_currentItem == null || !_prompts.Contains(_currentItem))
            {
                DiagnosticMessageBox.Show("먼저 리스트에서 삭제할 항목을 선택하세요.", "알림");
                return;
            }
            if (DiagnosticMessageBox.Show($"'{_currentItem.Title}' 항목을 삭제하시겠습니까?", "확인", MessageBoxButtons.YesNo) == DialogResult.Yes)
            {
                _prompts.Remove(_currentItem);
                _service.SavePrompts(_prompts);
                RefreshListBox();
                PromptSettingsSaved?.Invoke(this, EventArgs.Empty);
            }
        }
        private void btnSavePrompts_Click(object sender, EventArgs e)
        {
            SaveCurrentPrompt();
        }

        private bool SaveCurrentPrompt(bool showSuccessMessage = true, bool syncLastRun = true)
        {
            string newTitle = txtTitle.Text.Trim();
            if (string.IsNullOrWhiteSpace(newTitle))
            {
                DiagnosticMessageBox.Show("프롬프트 '제목'을 입력해야 합니다.", "오류");
                return false;
            }
            if (_currentItem == null) { _currentItem = new PromptItem(); }
            bool isNewItem = !_prompts.Any(p => p.Id == _currentItem.Id);
            if (_prompts.Any(p => p.Id != _currentItem.Id && p.Title.Equals(newTitle, StringComparison.OrdinalIgnoreCase)))
            {
                DiagnosticMessageBox.Show($"'이름(Title)'이 중복됩니다: {newTitle}\n\nAI가 예측에 사용하는 '이름(Title)'은 고유해야 합니다.", "Title 중복 오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            string promptConflictMessage;
            if (_tempPromptKey != Keys.None && TryGetHotkeyConflict(HotkeyTarget.Prompt, _tempPromptKey, _tempPromptModifiers, out promptConflictMessage))
            {
                ShowHotkeyValidationMessage(HotkeyTarget.Prompt, "단축키 중복", promptConflictMessage);
                DiagnosticMessageBox.Show(promptConflictMessage + "\n중복된 단축키를 수정한 뒤 다시 저장해 주세요.", "단축키 중복 오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return false;
            }
            ClearHotkeyValidationMessage(HotkeyTarget.Prompt);
            if (!ApplySystemPromptSelection()) return false;
            FollowingActionComboItem followingSelection = GetSelectedFollowingActionComboItem();
            if ((_isFollowingActionNewMode || followingSelection?.PresetId != null)
                && !TryApplyFollowingActionPresetEdits()) return false;
            _currentItem.Title = newTitle;
            _currentItem.Prompt = txtPrompt.Text;
            _currentItem.Hotkey = _tempPromptKey;
            _currentItem.HotkeyModifiers = _tempPromptModifiers;
            _currentItem.IsAutoTarget = chkIsAutoTarget.Checked;
            _currentItem.Description = txtDescription.Text ?? string.Empty;
            _currentItem.Department = cmbDepartment.SelectedItem?.ToString() ?? "일반";

            string selThinking = cmbEnableThinking.SelectedItem?.ToString();
            _currentItem.EnableThinking = string.Equals(selThinking, "True", StringComparison.OrdinalIgnoreCase);

            // Set CreatorId if empty (Initial save)
            if (string.IsNullOrEmpty(_currentItem.CreatorId))
            {
                _currentItem.CreatorId = txtUserId.Text.Trim();
            }
            // [New] UI -> List parsing
            var args = txtArguments.Text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                        .Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)).ToList();
            // [Auto-Detection] Scan prompt for {variable} patterns using robust balanced brace logic
            var promptText = txtPrompt.Text;
            var detectedArgs = PromptItem.DetectParameters(promptText);
            // [New] Update UI and local item with detected arguments
            if (detectedArgs.Count > 0)
            {
                txtArguments.Text = string.Join(", ", detectedArgs);
            }
            foreach (var da in detectedArgs)
            {
                if (!args.Contains(da))
                {
                    args.Add(da);
                }
            }
            _currentItem.Arguments = args;
            _currentItem.Keywords = txtKeywords.Text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                        .Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)).ToList();
            ApplyFollowingActionSelectionToCurrentItem();
            _currentItem.ActionType = cmbActionType.SelectedValue != null ? (PromptActionType)cmbActionType.SelectedValue : PromptActionType.Replace;
            _currentItem.PostActionDelaySeconds = numericUpDown1 == null ? 0m : ClampPostActionDelay(numericUpDown1.Value);
            _currentItem.PostActionHotkey = _tempPostActionKey;
            _currentItem.PostActionHotkeyModifiers = _tempPostActionModifiers;
            // [Migration] Per-prompt temperature is no longer saved from the Prompt tab UI.
            // _currentItem.Temperature = (double)numTemperature.Value;
            _currentItem.ToolNone = checkBoxToolNone.Checked;
            _currentItem.Tools = txtTool.Text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries)
                                           .Select(s => s.Trim()).Where(s => !string.IsNullOrEmpty(s)).ToList();
            if (isNewItem) { _prompts.Add(_currentItem); }
            _service.SavePrompts(_prompts);
            RefreshListBox();

            // [New] Background LAST SAVED sync
            if (syncLastRun && _currentItem != null && _currentItem.IsShared && _currentItem.CreatorId == txtUserId.Text.Trim() && !string.IsNullOrEmpty(txtPromptHubUrl.Text.Trim()))
            {
                string hubUrl = txtPromptHubUrl.Text.Trim();
                Guid pId = _currentItem.Id;
                string cId = _currentItem.CreatorId;
                string promptBody = _currentItem.Prompt;
                string sysPrompt = _currentItem.SystemPromptId.HasValue
                    ? SystemPromptCatalog.Resolve(_currentItem, _service.LoadServerSettings()) : _currentItem.SystemPrompt;

                Task.Run(async () =>
                {
                    try
                    {
                        var hub = new ManagementHubClient(hubUrl);
                        await hub.UpdateLastRunAsync(pId, cId, promptBody, sysPrompt);
                    }
                    catch (Exception ex) { LoggingService.AppendToLog("Settings LastSavedSync Error", ex.Message); }
                });
            }

            if (showSuccessMessage)
            {
                DiagnosticMessageBox.Show("프롬프트가 저장되었습니다.", "성공");
            }
            PromptSettingsSaved?.Invoke(this, EventArgs.Empty);
            return true;
        }
        private void UpdateToolNoneUiState()
        {
            if (txtTool == null || checkBoxToolNone == null)
            {
                return;
            }

            txtTool.Enabled = !checkBoxToolNone.Checked;
        }

        private void btnSaveServer_Click(object sender, EventArgs e)
        {
            HotkeyTarget conflictTarget;
            string conflictMessage;
            if (!ValidateBuiltinHotkeysBeforeSave(out conflictTarget, out conflictMessage))
            {
                ShowHotkeyValidationMessage(conflictTarget, "단축키 중복", conflictMessage);
                DiagnosticMessageBox.Show(conflictMessage + "\n중복된 단축키를 수정한 뒤 다시 저장해 주세요.", "단축키 중복 오류", MessageBoxButtons.OK, MessageBoxIcon.Error);
                return;
            }

            ClearAllHotkeyValidationMessages();

            string userId = Program.NormalizeUserId(txtUserId.Text);
            var serverSettings = new ServerSettings
            {
                BaseUrl = txtBaseUrl.Text.Trim(),
                ModelName = txtModelName.Text.Trim(),
                ServiceProvider = ServerSettings.NormalizeServiceProvider(cmbSevrviceProvider.SelectedItem == null ? null : cmbSevrviceProvider.SelectedItem.ToString()),
                ApiKey = txtApiKey.Text.Trim(),
                BaseSystemPrompt = GetBaseSystemPromptToSave(),
                SystemPrompts = _service.LoadServerSettings().SystemPrompts,
                RemovalRegex = txtRemovalRegex.Text.Trim(),
                ExtractionRegex = txtExtractionRegex.Text.Trim(),
                LogPayloads = chkLogPayloads.Checked,
                OcrActionType = cmbOcrActionType.SelectedValue != null ? (PromptActionType)cmbOcrActionType.SelectedValue : PromptActionType.AppendNewline,
                UserId = userId,
                PromptHubUrl = txtPromptHubUrl.Text.Trim(),
                // [New] Custom Hotkeys
                SttHotkey = _tempSttKey,
                SttModifiers = _tempSttModifiers,
                AutoRunHotkey = _tempAutoRunKey,
                AutoRunModifiers = _tempAutoRunModifiers,
                OcrRedHotkey = _tempOcrKey,
                OcrRedModifiers = _tempOcrModifiers,
                OcrGreenHotkey = _tempOcrGreenKey,
                OcrGreenModifiers = _tempOcrGreenModifiers,
                OcrBlueHotkey = _tempOcrBlueKey,
                OcrBlueModifiers = _tempOcrBlueModifiers,
                OcrRoiHotkey = _tempOcrRoiKey,
                OcrRoiModifiers = _tempOcrRoiModifiers,
                UseSystemTools = true,
                OcrApiUrl = textBox1.Text.Trim(),
                OcrModelName = textBox2.Text.Trim(),
                OcrApiKey = textBox3.Text.Trim(),
                OcrSystemPrompt = textBox4.Text.Trim(),
                Temperature = (double)numTemperature.Value,
                UseModelDefaultTemperature = defaultTemperature.Checked
            };
            _service.SaveServerSettings(serverSettings);
            _baseSystemPrompt = serverSettings.BaseSystemPrompt;
            _ = RefreshBuildDateLabelAsync(serverSettings.PromptHubUrl);
            SaveSttSettings();
            DiagnosticMessageBox.Show("서버 설정이 저장되었습니다.", "성공");
            txtUserId.Text = serverSettings.UserId;
            ServerSettingsSaved?.Invoke(this, EventArgs.Empty);
        }
        private async void btnResetServer_Click(object sender, EventArgs e)
        {
            string message =
                "Reset system settings to defaults?\n\n" +
                "Items kept:\n" +
                "- API Key / OCR API Key\n" +
                "- User ID\n" +
                "- Prompt settings\n" +
                "- Tool settings\n" +
                "- Main panel window position, capture areas, and pinned target";

            if (DiagnosticMessageBox.Show(message, "Confirm Defaults", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            try
            {
                string currentHubUrl = txtPromptHubUrl.Text.Trim();
                var preservedSettings = new ServerSettings(initializeDefaults: false)
                {
                    ApiKey = txtApiKey.Text.Trim(),
                    OcrApiKey = textBox3.Text.Trim(),
                    SystemPrompts = _service.LoadServerSettings().SystemPrompts,
                    UserId = Program.NormalizeUserId(txtUserId.Text)
                };

                var loadResult = await DefaultSettingsProvider.Instance.LoadAsync(new DefaultSettingsLoadOptions
                {
                    PreferredHubUrl = currentHubUrl,
                    BypassCache = true,
                    UseCache = false
                });

                var defaultSettings = DefaultSettingsProvider.Instance.CreateServerSettings(
                    loadResult.Bundle,
                    preservedSettings,
                    loadResult.EffectiveHubUrl);
                var defaultSttSettings = DefaultSettingsProvider.Instance.CreateSttSettings(
                    loadResult.Bundle,
                    _sttSettingsService.Load());
                var defaultMainPanelSettings = DefaultSettingsProvider.Instance.CreateMainPanelSettings(
                    loadResult.Bundle,
                    _mainPanelSettingsService.Load());

                txtBaseUrl.Text = defaultSettings.BaseUrl;
                txtModelName.Text = defaultSettings.ModelName;
                cmbSevrviceProvider.SelectedItem = ServerSettings.NormalizeServiceProvider(defaultSettings.ServiceProvider);
                LoadSystemPromptSettings(defaultSettings);
                txtRemovalRegex.Text = defaultSettings.RemovalRegex;
                txtExtractionRegex.Text = defaultSettings.ExtractionRegex;
                chkLogPayloads.Checked = defaultSettings.LogPayloads;
                cmbOcrActionType.SelectedValue = defaultSettings.OcrActionType;
                txtUserId.Text = defaultSettings.UserId;
                txtPromptHubUrl.Text = defaultSettings.PromptHubUrl;

                textBox1.Text = defaultSettings.OcrApiUrl;
                textBox2.Text = defaultSettings.OcrModelName;
                textBox3.Text = defaultSettings.OcrApiKey;
                textBox4.Text = defaultSettings.OcrSystemPrompt;
                _tempSttKey = defaultSettings.SttHotkey;
                _tempSttModifiers = defaultSettings.SttModifiers;
                _tempAutoRunKey = defaultSettings.AutoRunHotkey;
                _tempAutoRunModifiers = defaultSettings.AutoRunModifiers;
                _tempOcrKey = defaultSettings.OcrRedHotkey;
                _tempOcrModifiers = defaultSettings.OcrRedModifiers;
                _tempOcrGreenKey = defaultSettings.OcrGreenHotkey;
                _tempOcrGreenModifiers = defaultSettings.OcrGreenModifiers;
                _tempOcrBlueKey = defaultSettings.OcrBlueHotkey;
                _tempOcrBlueModifiers = defaultSettings.OcrBlueModifiers;
                _tempOcrRoiKey = defaultSettings.OcrRoiHotkey;
                _tempOcrRoiModifiers = defaultSettings.OcrRoiModifiers;
                UpdateHotkeyLabel(lblOcrHotkeyDisplayGreen, _tempOcrGreenKey, _tempOcrGreenModifiers);
                UpdateHotkeyLabel(lblOcrHotkeyDisplayBlue, _tempOcrBlueKey, _tempOcrBlueModifiers);
                UpdateHotkeyLabel(lblOcrHotkeyDisplayOCRROI, _tempOcrRoiKey, _tempOcrRoiModifiers);
                UpdateHotkeyLabel(label28, _tempSttKey, _tempSttModifiers);
                UpdateHotkeyLabel(lblAutoRunHotkeyDisplay, _tempAutoRunKey, _tempAutoRunModifiers);
                UpdateHotkeyLabel(lblOcrHotkeyDisplayRed, _tempOcrKey, _tempOcrModifiers);
                UpdateButtonTexts();
                ClearAllHotkeyValidationMessages();
                numTemperature.Value = (decimal)defaultSettings.Temperature;
                defaultTemperature.Checked = defaultSettings.UseModelDefaultTemperature;
                UpdateMaxTokensLabel();
                ResetSttSettingsControls(defaultSttSettings, defaultMainPanelSettings);
                UpdateRegexTagPreviewLabels();

                if (!loadResult.UsedWebHub)
                {
                    DiagnosticMessageBox.Show(
                        "WebHub defaults could not be refreshed, so local defaults were applied.",
                        "Defaults Applied",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Information);
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Default Settings Reset Error", ex.ToString());
                DiagnosticMessageBox.Show(
                    "Could not apply defaults.\n" + ex.Message,
                    "Defaults Error",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Error, exception: ex);
            }
        }

        private void InitializeTaskbarPinControl()
        {
            if (chkTaskbarButton == null)
            {
                return;
            }

            SetTaskbarPinChecked(TaskbarPinService.IsCurrentExecutablePinned());
        }

        private void SetTaskbarPinChecked(bool isChecked)
        {
            if (chkTaskbarButton == null)
            {
                return;
            }

            _updatingTaskbarPinCheck = true;
            try
            {
                chkTaskbarButton.Checked = isChecked;
            }
            finally
            {
                _updatingTaskbarPinCheck = false;
            }
        }

        private void chkTaskbarButton_CheckedChanged(object sender, EventArgs e)
        {
            if (_isLoading || _updatingTaskbarPinCheck || chkTaskbarButton == null)
            {
                return;
            }

            ApplyTaskbarPinSelection(chkTaskbarButton.Checked);
        }

        private void ApplyTaskbarPinSelection(bool shouldPin)
        {
            bool previousEnabled = chkTaskbarButton.Enabled;
            Cursor previousCursor = Cursor.Current;
            chkTaskbarButton.Enabled = false;
            Cursor.Current = Cursors.WaitCursor;
            try
            {
                TaskbarPinResult result = shouldPin
                    ? TaskbarPinService.PinCurrentExecutable()
                    : TaskbarPinService.UnpinCurrentExecutable();
                bool currentPinnedState = TaskbarPinService.IsCurrentExecutablePinned();
                SetTaskbarPinChecked(currentPinnedState);

                if (!result.Success)
                {
                    LoggingService.AppendToLog("Taskbar Pin Update Failed", result.Message);
                    DiagnosticMessageBox.Show(
                        "작업표시줄 등록을 자동 처리하지 못했습니다.\nWindows 정책상 수동 고정이 필요할 수 있습니다.",
                        "작업표시줄 등록",
                        MessageBoxButtons.OK,
                        MessageBoxIcon.Warning);
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Taskbar Pin Update Error", ex.ToString());
                SetTaskbarPinChecked(TaskbarPinService.IsCurrentExecutablePinned());
                DiagnosticMessageBox.Show(
                    "작업표시줄 등록 처리 중 오류가 발생했습니다.",
                    "작업표시줄 등록",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning, exception: ex);
            }
            finally
            {
                Cursor.Current = previousCursor;
                if (!IsDisposed && chkTaskbarButton != null)
                {
                    chkTaskbarButton.Enabled = previousEnabled;
                }
            }
        }

        private void UpdateMaxTokensLabel()
        {
            if (LblMaxTokens == null)
            {
                return;
            }

            LblMaxTokens.Text = string.Empty;
            try
            {
                DefaultSettingsLoadResult result = DefaultSettingsProvider.Instance.GetLastResultOrLocal();
                long? maxTokens = result?.Bundle?.GetKnownMaxTokens();
                if (maxTokens.HasValue)
                {
                    LblMaxTokens.Text = maxTokens.Value.ToString(CultureInfo.InvariantCulture);
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Max Tokens Label Error", ex.ToString());
            }
        }

        private void UpdateBuildDateLabel(DateTime? latestBuildTime)
        {
            if (LblBuildDate == null)
            {
                return;
            }

            DateTime currentBuildTime;
            string currentBuildFailure;
            bool hasCurrentBuildTime = ApplicationVersionInfo.TryGetBuildTime(
                out currentBuildTime,
                out currentBuildFailure);
            if (!hasCurrentBuildTime)
            {
                LoggingService.AppendToLog("Build Date Label Error", currentBuildFailure);
            }

            string currentText = hasCurrentBuildTime
                ? ApplicationVersionInfo.FormatBuildTime(currentBuildTime)
                : "알 수 없음";
            if (!latestBuildTime.HasValue)
            {
                LblBuildDate.Text = currentText;
                return;
            }

            string latestText = ApplicationVersionInfo.FormatBuildTime(latestBuildTime.Value);
            if (string.IsNullOrWhiteSpace(latestText))
            {
                LblBuildDate.Text = currentText;
                return;
            }

            if (hasCurrentBuildTime && BuildDateTextsMatch(currentBuildTime, latestBuildTime.Value))
            {
                LblBuildDate.Text = currentText + " (최신)";
                return;
            }

            LblBuildDate.Text = currentText + " (최신: " + latestText + ")";
        }

        private async Task RefreshBuildDateLabelAsync(string hubUrl)
        {
            int requestId = ++_buildDateRefreshRequestId;
            UpdateBuildDateLabel(null);
            if (string.IsNullOrWhiteSpace(hubUrl))
            {
                return;
            }

            try
            {
                ApplicationUpdateCheckResult result = await new ApplicationUpdateService()
                    .CheckForUpdateAsync(hubUrl)
                    .ConfigureAwait(true);
                DateTime latestBuildTime;
                if (!IsDisposed &&
                    requestId == _buildDateRefreshRequestId &&
                    result != null &&
                    TryGetLatestBuildTime(result.UpdateInfo, out latestBuildTime))
                {
                    UpdateBuildDateLabel(latestBuildTime);
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Build Date Latest Check Error", ex.ToString());
            }
        }

        private static bool TryGetLatestBuildTime(ApplicationUpdateInfo updateInfo, out DateTime buildTime)
        {
            buildTime = DateTime.MinValue;
            if (updateInfo == null || string.IsNullOrWhiteSpace(updateInfo.BuildDate))
            {
                return false;
            }

            DateTimeOffset parsedOffset;
            if (DateTimeOffset.TryParse(
                updateInfo.BuildDate,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeUniversal | DateTimeStyles.AdjustToUniversal,
                out parsedOffset))
            {
                buildTime = parsedOffset.LocalDateTime;
                return true;
            }

            DateTime parsedDate;
            if (DateTime.TryParse(
                updateInfo.BuildDate,
                CultureInfo.InvariantCulture,
                DateTimeStyles.AssumeLocal,
                out parsedDate))
            {
                buildTime = parsedDate.Kind == DateTimeKind.Utc
                    ? parsedDate.ToLocalTime()
                    : parsedDate;
                return true;
            }

            return false;
        }

        private static bool BuildDateTextsMatch(DateTime currentBuildTime, DateTime latestBuildTime)
        {
            return string.Equals(
                ApplicationVersionInfo.FormatBuildTime(currentBuildTime),
                ApplicationVersionInfo.FormatBuildTime(latestBuildTime),
                StringComparison.Ordinal);
        }

        private async Task HandleManualUpdateAsync()
        {
            if (button9 != null)
            {
                button9.Enabled = false;
            }

            Cursor previousCursor = Cursor.Current;
            Cursor.Current = Cursors.WaitCursor;
            try
            {
                await ApplicationUpdateCoordinator.HandleManualUpdateAsync(this, txtPromptHubUrl.Text.Trim());
            }
            finally
            {
                Cursor.Current = previousCursor;
                if (!IsDisposed && button9 != null)
                {
                    button9.Enabled = true;
                }
            }
        }
        private void btnAttachRag_Click(object sender, EventArgs e)
        {
            if (_currentItem == null) return;
            using (var dlg = new RagInputDialog(_currentItem.RagContent))
            {
                if (dlg.ShowDialog() == DialogResult.OK)
                {
                    _currentItem.RagContent = dlg.RagContent;
                    UpdateRagStatusLabel();
                }
            }
        }
        private void chkShowApiKey_CheckedChanged(object sender, EventArgs e)
        {
            txtApiKey.UseSystemPasswordChar = !chkShowApiKey.Checked;
        }
        private void lblRagStatus_Click(object sender, EventArgs e)
        {
            btnAttachRag_Click(sender, e);
        }
        public void ReloadPrompts(List<PromptItem> newPrompts)
        {
            string json = JsonConvert.SerializeObject(newPrompts);
            _prompts = JsonConvert.DeserializeObject<List<PromptItem>>(json);
            RefreshListBox();
            ReloadSttPromptOptions(_sttSettings == null ? null : _sttSettings.AutorunPromptId);
        }

        public void ReloadTools(List<ToolItem> newTools)
        {
            string json = JsonConvert.SerializeObject(newTools);
            _tools = JsonConvert.DeserializeObject<List<ToolItem>>(json);
            _currentTool = null;
            RefreshToolList();
        }

        private void RefreshListBox()
        {
            if (lbPrompts == null) return;
            Guid? selectedPromptId = _currentItem == null ? (Guid?)null : _currentItem.Id;
            lbPrompts.DataSource = null;
            lbPrompts.DataSource = _prompts;
            lbPrompts.DisplayMember = "Title";
            PromptItem selectedPrompt = selectedPromptId.HasValue
                ? _prompts.FirstOrDefault(prompt => prompt.Id == selectedPromptId.Value)
                : null;

            if (selectedPrompt != null)
            {
                lbPrompts.SelectedItem = selectedPrompt;
                _currentItem = selectedPrompt;
            }
            else if (_prompts.Any()) { lbPrompts.SelectedIndex = 0; }
            UpdateButtonTexts();
        }
        private void UpdateButtonTexts()
        {
            btnRecordHotkey.Text = (_tempPromptKey != Keys.None) ? "키 삭제" : "단축키 등록";
            button4.Text = (_tempPostActionKey != Keys.None) ? "키 삭제" : "단축키 등록";
            button2.Text = (_tempSttKey != Keys.None) ? "키 삭제" : "단축키 등록";
            btnRecordAutoRun.Text = (_tempAutoRunKey != Keys.None) ? "키 삭제" : "단축키 등록";
            btnRecordOcrRed.Text = (_tempOcrKey != Keys.None) ? "키 삭제" : "단축키 등록";
            btnRecordOcrGreen.Text = (_tempOcrGreenKey != Keys.None) ? "키 삭제" : "단축키 등록";
            btnRecordOcrBlue.Text = (_tempOcrBlueKey != Keys.None) ? "키 삭제" : "단축키 등록";
            btnRecordOCRROI.Text = (_tempOcrRoiKey != Keys.None) ? "키 삭제" : "단축키 등록";
        }
        private void HandleHotkeyButtonClick(HotkeyTarget target)
        {
            switch (target)
            {
                case HotkeyTarget.Prompt:
                    if (_tempPromptKey != Keys.None)
                    {
                        _tempPromptKey = Keys.None;
                        _tempPromptModifiers = 0;
                        UpdateHotkeyLabel(lblHotkeyDisplay, Keys.None, 0);
                        btnRecordHotkey.Text = "단축키 등록";
                        ClearHotkeyValidationMessage(HotkeyTarget.Prompt);
                        return;
                    }

                    break;
                case HotkeyTarget.PostActionShortcut:
                    if (_tempPostActionKey != Keys.None)
                    {
                        _tempPostActionKey = Keys.None;
                        _tempPostActionModifiers = 0;
                        UpdateHotkeyLabel(label32, Keys.None, 0);
                        button4.Text = "단축키 등록";
                        ClearHotkeyValidationMessage(HotkeyTarget.PostActionShortcut);
                        return;
                    }

                    break;
                case HotkeyTarget.OcrRed:
                    if (_tempOcrKey != Keys.None)
                    {
                        _tempOcrKey = Keys.None;
                        _tempOcrModifiers = 0;
                        UpdateHotkeyLabel(lblOcrHotkeyDisplayRed, Keys.None, 0);
                        btnRecordOcrRed.Text = "단축키 등록";
                        ClearHotkeyValidationMessage(HotkeyTarget.OcrRed);
                        return;
                    }

                    break;
                case HotkeyTarget.Stt:
                    if (_tempSttKey != Keys.None)
                    {
                        _tempSttKey = Keys.None;
                        _tempSttModifiers = 0;
                        UpdateHotkeyLabel(label28, Keys.None, 0);
                        button2.Text = "단축키 등록";
                        ClearHotkeyValidationMessage(HotkeyTarget.Stt);
                        return;
                    }

                    break;
                case HotkeyTarget.AutoRun:
                    if (_tempAutoRunKey != Keys.None)
                    {
                        _tempAutoRunKey = Keys.None;
                        _tempAutoRunModifiers = 0;
                        UpdateHotkeyLabel(lblAutoRunHotkeyDisplay, Keys.None, 0);
                        btnRecordAutoRun.Text = "단축키 등록";
                        ClearHotkeyValidationMessage(HotkeyTarget.AutoRun);
                        return;
                    }

                    break;
                case HotkeyTarget.OcrGreen:
                    if (_tempOcrGreenKey != Keys.None)
                    {
                        _tempOcrGreenKey = Keys.None;
                        _tempOcrGreenModifiers = 0;
                        UpdateHotkeyLabel(lblOcrHotkeyDisplayGreen, Keys.None, 0);
                        btnRecordOcrGreen.Text = "단축키 등록";
                        ClearHotkeyValidationMessage(HotkeyTarget.OcrGreen);
                        return;
                    }

                    break;
                case HotkeyTarget.OcrBlue:
                    if (_tempOcrBlueKey != Keys.None)
                    {
                        _tempOcrBlueKey = Keys.None;
                        _tempOcrBlueModifiers = 0;
                        UpdateHotkeyLabel(lblOcrHotkeyDisplayBlue, Keys.None, 0);
                        btnRecordOcrBlue.Text = "단축키 등록";
                        ClearHotkeyValidationMessage(HotkeyTarget.OcrBlue);
                        return;
                    }

                    break;
                case HotkeyTarget.OcrRoi:
                    if (_tempOcrRoiKey != Keys.None)
                    {
                        _tempOcrRoiKey = Keys.None;
                        _tempOcrRoiModifiers = 0;
                        UpdateHotkeyLabel(lblOcrHotkeyDisplayOCRROI, Keys.None, 0);
                        btnRecordOCRROI.Text = "단축키 등록";
                        ClearHotkeyValidationMessage(HotkeyTarget.OcrRoi);
                        return;
                    }

                    break;
            }

            StartRecording(target);
        }
        private void btnMoveUp_Click(object sender, EventArgs e)
        {
            int index = lbPrompts.SelectedIndex;
            if (index > 0)
            {
                var item = _prompts[index];
                _prompts.RemoveAt(index);
                _prompts.Insert(index - 1, item);
                _service.SavePrompts(_prompts);
                RefreshListBox();
                lbPrompts.SelectedIndex = index - 1;
                PromptSettingsSaved?.Invoke(this, EventArgs.Empty);
            }
        }
        private void btnMoveDown_Click(object sender, EventArgs e)
        {
            int index = lbPrompts.SelectedIndex;
            if (index >= 0 && index < _prompts.Count - 1)
            {
                var item = _prompts[index];
                _prompts.RemoveAt(index);
                _prompts.Insert(index + 1, item);
                _service.SavePrompts(_prompts);
                RefreshListBox();
                lbPrompts.SelectedIndex = index + 1;
                PromptSettingsSaved?.Invoke(this, EventArgs.Empty);
            }
        }
        private void UpdateRagStatusLabel()
        {
            if (_currentItem != null && !string.IsNullOrEmpty(_currentItem.RagContent))
            {
                string firstLine = _currentItem.RagContent.Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? "";
                if (firstLine.Length > 20) firstLine = firstLine.Substring(0, 20) + "...";
                lblRagStatus.Text = firstLine;
            }
            else
            {
                lblRagStatus.Text = "(RAG 내용 없음)";
            }
        }
        private void btnLoopOptimzePrompt_Click(object sender, EventArgs e)
        {
            DiagnosticMessageBox.Show("Prompt optimize loop is temporarily disabled.", "Notice");
        }
        private async void btnCopyOptimizePrompt_Click(object sender, EventArgs e)
        {
            try
            {
                string refinementPrompt = await BuildRefinementPromptAsync();
                if (string.IsNullOrWhiteSpace(refinementPrompt))
                {
                    DiagnosticMessageBox.Show("복사할 프롬프트를 생성하지 못했습니다.", "알림");
                    return;
                }

                Clipboard.SetText(refinementPrompt);
                DiagnosticMessageBox.Show("허브 데이터와 시스템 도구 정보가 포함된 최적화 요청 프롬프트가 클립보드에 복사되었습니다.", "알림");
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("Copy Optimize Prompt Error", ex.ToString());
                DiagnosticMessageBox.Show($"최적화 프롬프트 복사 중 오류가 발생했습니다.\r\n{ex.Message}", "오류", exception: ex);
            }
        }
        #if false
        private void btnLoopOptimzePrompt_Legacy_Click(object sender, EventArgs e)
        {
            if (_currentItem == null)
            {
                DiagnosticMessageBox.Show("개선 루프를 실행할 프롬프트를 선택해주세요.", "알림");
                return;
            }
            using (var loopForm = new OptimizeLoopForm(_currentItem, _mainFormInstance.CurrentServerSettings))
            {
                loopForm.ShowDialog(this);
            }
        }
        private async void btnCopyOptimizePrompt_Legacy_Click(object sender, EventArgs e)
        {
            string refinementPrompt = await BuildRefinementPromptAsync();
            Clipboard.SetText(refinementPrompt);
            DiagnosticMessageBox.Show("허브 데이터와 시스템 도구 정보가 포함된 최적화 요청 프롬프트가 클립보드에 복사되었습니다.", "알림");
        }
        #endif
        private void btnAutoSelectPrompt_Click(object sender, EventArgs e)
        {
            AutoPromptSelectionDefinition definition =
                AutoPromptSelectionDefinitionBuilder.Build(_service.LoadPrompts());
            if (definition.Candidates.Count == 0)
            {
                string details = definition.Diagnostics.Count == 0
                    ? "저장된 자동 선택 프롬프트가 없습니다."
                    : string.Join(Environment.NewLine, definition.Diagnostics.Select(diagnostic =>
                        "- " + diagnostic.PromptTitle + ": " + diagnostic.Message));
                DiagnosticMessageBox.Show(
                    details,
                    "전체 AI 선택 기준 프롬프트 확인",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Information);
                return;
            }

            ShowReadOnlyTextDialog(
                "전체 AI 선택 기준 프롬프트 확인",
                AutoPromptSelectionPromptBuilder.BuildAvailableTasksSection(definition));
        }
        private Task<string> BuildRefinementPromptAsync()
        {
            string argsStr = string.Join(", ", txtArguments.Text.Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(s => s.Trim()));
            var request = new PromptRefinementPromptRequest
            {
                Title = txtTitle.Text,
                Description = txtDescription.Text,
                CurrentPrompt = txtPrompt.Text,
                Arguments = argsStr,
                AllowedTools = checkBoxToolNone.Checked ? "" : txtTool.Text,
                ExtractionRegex = txtExtractionRegex.Text
            };
            return PromptRefinementPromptBuilder.BuildAsync(request, _service, _mainFormInstance?.CurrentServerSettings);
        }

        private void ConfigureRegexTagPreviewLabels()
        {
            ConfigureRegexTagPreviewPanel(flowLayoutPanel22);
            ConfigureRegexTagPreviewPanel(flowLayoutPanel18);
            ConfigureRegexTagPreviewLabel(LblRemover);
            ConfigureRegexTagPreviewLabel(LblExtractor);
        }

        private void ConfigureRegexTagPreviewPanel(FlowLayoutPanel panel)
        {
            if (panel == null) return;

            panel.WrapContents = false;
        }

        private void ConfigureRegexTagPreviewLabel(Label label)
        {
            if (label == null) return;

            label.AutoSize = true;
            label.ForeColor = Color.DimGray;
        }

        private void UpdateRegexTagPreviewLabels()
        {
            if (LblRemover != null)
            {
                LblRemover.Text = BuildRegexTagPreviewText(txtRemovalRegex.Text);
            }

            if (LblExtractor != null)
            {
                LblExtractor.Text = BuildRegexTagPreviewText(txtExtractionRegex.Text, true);
            }
        }

        private string BuildRegexTagPreviewText(string regex, bool preferExtractionShape = false)
        {
            return RegexTagPreviewFormatter.Build(regex, preferExtractionShape);
        }

        private void chkAutoRun_CheckedChanged(object sender, EventArgs e)
        {
            if (_isLoading) return;
            try
            {
                string runKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
                using (var key = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(runKeyPath, true))
                {
                    if (key == null) return;
                    if (chkAutoRun.Checked)
                    {
                        string currentCommand = Program.BuildStartupLaunchCommand();
                        List<string> duplicateValues = new List<string>();
                        // Find all entries pointing to LMReplacer.exe
                        foreach (string name in key.GetValueNames())
                        {
                            object val = key.GetValue(name);
                            if (val != null && val.ToString().IndexOf("LMReplacer.exe", StringComparison.OrdinalIgnoreCase) >= 0)
                            {
                                // If it's exactly already registered with same name/path, we skip warning for that
                                if (name == "LMReplacer" && Program.IsCurrentAutoRunCommand(val.ToString()))
                                    continue;
                                duplicateValues.Add(name);
                            }
                        }
                        if (duplicateValues.Count > 0)
                        {
                            string msg = "기존에 등록된 시작 프로그램 항목이 감지되었습니다:\n" +
                                         string.Join(", ", duplicateValues) +
                                         "\n\n기존 등록을 삭제하고 현재 경로로 새로 등록하시겠습니까?";
                            if (DiagnosticMessageBox.Show(msg, "시작 프로그램 중복 확인", MessageBoxButtons.YesNo, MessageBoxIcon.Question) == DialogResult.Yes)
                            {
                                // Remove all old duplicates (including different names pointing to this exe)
                                foreach (var name in duplicateValues)
                                {
                                    key.DeleteValue(name, false);
                                }
                            }
                        }
                        key.SetValue("LMReplacer", currentCommand);
                    }
                    else
                    {
                        key.DeleteValue("LMReplacer", false);
                    }
                }
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("AutoRun Update Error", ex.Message);
            }
        }
        private async void btnShare_Click(object sender, EventArgs e)
        {
            if (_currentItem == null)
            {
                DiagnosticMessageBox.Show("공유할 프롬프트를 먼저 선택하세요.", "알림");
                return;
            }
            string currentUserId = txtUserId.Text.Trim();
            if (string.IsNullOrEmpty(currentUserId))
            {
                DiagnosticMessageBox.Show("시스템 설정에서 'User ID'를 먼저 입력해주세요.", "알림");
                return;
            }

            // [New] Always Save locally before Sharing
            if (!SaveCurrentPrompt(showSuccessMessage: false, syncLastRun: false))
            {
                return;
            }

            _currentItem.CreatorId = currentUserId;
            this.Cursor = Cursors.WaitCursor;
            bool hubShareSucceeded = false;
            try
            {
                ManagementHubClient hub = new ManagementHubClient(txtPromptHubUrl.Text.Trim());
                PromptHubResult result = await hub.SharePromptAsync(
                    _currentItem,
                    _mainFormInstance.CurrentServerSettings,
                    _service.LoadTools());
                if (result.Success)
                {
                    hubShareSucceeded = true;
                    string url = $"{txtPromptHubUrl.Text.Trim()}/?id={_currentItem.Id}";
                    PromptShareStateTransitionResult transition =
                        _promptShareStateTransition.Commit(
                            _currentItem,
                            _prompts,
                            true,
                            url);
                    string confirmationStatus = transition.ConfirmationPageOpened
                        ? "\n확인을 위해 웹페이지를 열었습니다."
                        : "\n공유는 완료됐지만 확인 웹페이지를 열지 못했습니다.";
                    DiagnosticMessageBox.Show(
                        $"'{_currentItem.Title}' 프롬프트를 성공적으로 공유했습니다." +
                        confirmationStatus,
                        "공유 성공");
                }
                else
                {
                    LoggingService.AppendToLog(
                        "Prompt Hub Share Failed",
                        result.ToDiagnosticString());
                    DiagnosticMessageBox.Show(result.Message, "공유 실패", exception: result.Exception, details: result.ToDiagnosticString());
                }
            }
            catch (Exception ex)
            {
                string message = hubShareSucceeded
                    ? $"허브 공유는 완료됐지만 로컬 상태 저장 중 오류가 발생했습니다: {ex.Message}"
                    : $"공유 중 오류 발생: {ex.Message}";
                DiagnosticMessageBox.Show(message, "오류", exception: ex);
            }
            finally
            {
                this.Cursor = Cursors.Default;
            }
        }
        private async void btnUnshare_Click(object sender, EventArgs e)
        {
             if (_currentItem == null) return;
             string currentUserId = txtUserId.Text.Trim();
             if (DiagnosticMessageBox.Show("허브에서 이 프롬프트를 삭제(공유 취소)하시겠습니까?", "확인", MessageBoxButtons.YesNo) == DialogResult.Yes)
             {
                 this.Cursor = Cursors.WaitCursor;
                 bool hubUnshareSucceeded = false;
                 try
                 {
                     ManagementHubClient hub = new ManagementHubClient(txtPromptHubUrl.Text.Trim());
                     PromptHubResult result =
                         await hub.UnsharePromptAsync(currentUserId, _currentItem.Id);
                     if (result.Success)
                     {
                         hubUnshareSucceeded = true;
                         string url = $"{txtPromptHubUrl.Text.Trim()}/unshare_confirm.html";
                         PromptShareStateTransitionResult transition =
                             _promptShareStateTransition.Commit(
                                 _currentItem,
                                 _prompts,
                                 false,
                                 url);
                         string confirmationStatus = transition.ConfirmationPageOpened
                             ? "\n확인 웹페이지를 열었습니다."
                             : "\n공유 취소는 완료됐지만 확인 웹페이지를 열지 못했습니다.";
                         DiagnosticMessageBox.Show(
                             $"'{_currentItem.Title}' 공유를 취소했습니다." +
                             confirmationStatus,
                             "취소 성공");
                     }
                     else
                     {
                         LoggingService.AppendToLog(
                             "Prompt Hub Unshare Failed",
                             result.ToDiagnosticString());
                         DiagnosticMessageBox.Show(result.Message, "공유 취소 실패", exception: result.Exception, details: result.ToDiagnosticString());
                     }
                 }
                 catch (Exception ex)
                 {
                     string message = hubUnshareSucceeded
                         ? $"허브 공유 취소는 완료됐지만 로컬 상태 저장 중 오류가 발생했습니다: {ex.Message}"
                         : $"취소 중 오류 발생: {ex.Message}";
                     DiagnosticMessageBox.Show(message, "오류", exception: ex);
                 }
                 finally
                 {
                     this.Cursor = Cursors.Default;
                 }
             }
        }
        // === Hotkey Recording Logic ===
        private void SuspendRegisteredHotkeysForRecording()
        {
            if (_mainFormInstance == null || _registeredHotkeysSuspendedForRecording)
            {
                return;
            }

            _mainFormInstance.SuspendRegisteredHotkeysForCapture();
            _registeredHotkeysSuspendedForRecording = true;
        }

        private void ResumeRegisteredHotkeysAfterRecording()
        {
            if (!_registeredHotkeysSuspendedForRecording)
            {
                return;
            }

            _registeredHotkeysSuspendedForRecording = false;
            _mainFormInstance?.ResumeRegisteredHotkeysAfterCapture(this);
        }

        private void StartRecording(HotkeyTarget target)
        {
            ResetAllRecordingStates();
            ClearHotkeyValidationMessage(target);
            SuspendRegisteredHotkeysForRecording();
            _recordingHotkeyTarget = target;

            switch (target)
            {
                case HotkeyTarget.Prompt:
                    lblHotkeyDisplay.Text = "입력 대기 중...";
                    lblHotkeyDisplay.ForeColor = System.Drawing.Color.Red;
                    btnRecordHotkey.BackColor = System.Drawing.Color.LightCoral;
                    break;
                case HotkeyTarget.PostActionShortcut:
                    label32.Text = "입력 대기 중...";
                    label32.ForeColor = System.Drawing.Color.Red;
                    button4.BackColor = System.Drawing.Color.LightCoral;
                    break;
                case HotkeyTarget.Stt:
                    label28.Text = "입력 대기 중...";
                    label28.ForeColor = System.Drawing.Color.Red;
                    button2.BackColor = System.Drawing.Color.LightCoral;
                    break;
                case HotkeyTarget.AutoRun:
                    lblAutoRunHotkeyDisplay.Text = "입력 대기 중...";
                    lblAutoRunHotkeyDisplay.ForeColor = System.Drawing.Color.Red;
                    btnRecordAutoRun.BackColor = System.Drawing.Color.LightCoral;
                    break;
                case HotkeyTarget.OcrRed:
                    lblOcrHotkeyDisplayRed.Text = "입력 대기 중...";
                    lblOcrHotkeyDisplayRed.ForeColor = System.Drawing.Color.Red;
                    btnRecordOcrRed.BackColor = System.Drawing.Color.LightCoral;
                    break;
                case HotkeyTarget.OcrGreen:
                    lblOcrHotkeyDisplayGreen.Text = "입력 대기 중...";
                    lblOcrHotkeyDisplayGreen.ForeColor = System.Drawing.Color.Red;
                    btnRecordOcrGreen.BackColor = System.Drawing.Color.LightCoral;
                    break;
                case HotkeyTarget.OcrBlue:
                    lblOcrHotkeyDisplayBlue.Text = "입력 대기 중...";
                    lblOcrHotkeyDisplayBlue.ForeColor = System.Drawing.Color.Red;
                    btnRecordOcrBlue.BackColor = System.Drawing.Color.LightCoral;
                    break;
                case HotkeyTarget.OcrRoi:
                    lblOcrHotkeyDisplayOCRROI.Text = "입력 대기 중...";
                    lblOcrHotkeyDisplayOCRROI.ForeColor = System.Drawing.Color.Red;
                    btnRecordOCRROI.BackColor = System.Drawing.Color.LightCoral;
                    break;
            }
        }
        private void ResetAllRecordingStates()
        {
            bool shouldResumeHotkeys = _registeredHotkeysSuspendedForRecording;
            _recordingHotkeyTarget = null;
            UpdateHotkeyLabel(lblHotkeyDisplay, _tempPromptKey, _tempPromptModifiers);
            UpdateHotkeyLabel(label32, _tempPostActionKey, _tempPostActionModifiers);
            UpdateHotkeyLabel(label28, _tempSttKey, _tempSttModifiers);
            UpdateHotkeyLabel(lblAutoRunHotkeyDisplay, _tempAutoRunKey, _tempAutoRunModifiers);
            UpdateHotkeyLabel(lblOcrHotkeyDisplayRed, _tempOcrKey, _tempOcrModifiers);
            UpdateHotkeyLabel(lblOcrHotkeyDisplayGreen, _tempOcrGreenKey, _tempOcrGreenModifiers);
            UpdateHotkeyLabel(lblOcrHotkeyDisplayBlue, _tempOcrBlueKey, _tempOcrBlueModifiers);
            UpdateHotkeyLabel(lblOcrHotkeyDisplayOCRROI, _tempOcrRoiKey, _tempOcrRoiModifiers);
            btnRecordHotkey.BackColor = System.Drawing.SystemColors.Control;
            button4.BackColor = System.Drawing.SystemColors.Control;
            btnRecordOcrGreen.BackColor = System.Drawing.SystemColors.Control;
            button2.BackColor = System.Drawing.SystemColors.Control;
            btnRecordAutoRun.BackColor = System.Drawing.SystemColors.Control;
            btnRecordOcrRed.BackColor = System.Drawing.SystemColors.Control;
            btnRecordOcrBlue.BackColor = System.Drawing.SystemColors.Control;
            btnRecordOCRROI.BackColor = System.Drawing.SystemColors.Control;
            UpdateButtonTexts();

            if (shouldResumeHotkeys)
            {
                ResumeRegisteredHotkeysAfterRecording();
            }
        }
        private void SettingForm_KeyDown(object sender, KeyEventArgs e)
        {
            if (_recordingHotkeyTarget == null) return;
            // Ignore modifier-only key presses
            if (e.KeyCode == Keys.ControlKey || e.KeyCode == Keys.ShiftKey || e.KeyCode == Keys.Menu) return;
            e.Handled = true;
            e.SuppressKeyPress = true;
            if (e.KeyCode == Keys.Escape)
            {
                ResetAllRecordingStates();
                return;
            }
            uint modifiers = 0;
            if (e.Control) modifiers |= (uint)GlobalHotkey.MOD_CONTROL;
            if (e.Shift) modifiers |= (uint)GlobalHotkey.MOD_SHIFT;
            if (e.Alt) modifiers |= (uint)GlobalHotkey.MOD_ALT;
            Keys key = e.KeyCode;
            HotkeyTarget target = _recordingHotkeyTarget.Value;
            if (target == HotkeyTarget.PostActionShortcut)
            {
                SetCurrentHotkey(target, key, modifiers);
                ClearHotkeyValidationMessage(target);
            }
            else
            {
                TryAssignHotkey(target, key, modifiers);
            }

            ResetAllRecordingStates();
        }
        private bool ValidateBuiltinHotkeysBeforeSave(out HotkeyTarget target, out string conflictMessage)
        {
            foreach (HotkeyTarget builtinTarget in BuiltinHotkeyTargets)
            {
                Keys key;
                uint modifiers;
                GetCurrentHotkey(builtinTarget, out key, out modifiers);
                if (TryGetHotkeyConflict(builtinTarget, key, modifiers, out conflictMessage))
                {
                    target = builtinTarget;
                    return false;
                }
            }

            target = HotkeyTarget.OcrRed;
            conflictMessage = null;
            return true;
        }
        private bool TryAssignHotkey(HotkeyTarget target, Keys key, uint modifiers)
        {
            string conflictMessage;
            if (TryGetHotkeyConflict(target, key, modifiers, out conflictMessage))
            {
                ShowHotkeyValidationMessage(target, "단축키 중복", conflictMessage + "\n기존 단축키를 유지합니다.");
                return false;
            }

            if (TryGetExternalHotkeyConflict(key, modifiers, out conflictMessage))
            {
                string message = conflictMessage + "\n기존 단축키를 유지합니다.";
                ShowHotkeyValidationMessage(target, "단축키 충돌", message);
                DiagnosticMessageBox.Show(message, "단축키 충돌", MessageBoxButtons.OK, MessageBoxIcon.Warning, this);
                return false;
            }

            SetCurrentHotkey(target, key, modifiers);
            ClearHotkeyValidationMessage(target);
            return true;
        }
        private bool TryGetHotkeyConflict(HotkeyTarget target, Keys key, uint modifiers, out string conflictMessage)
        {
            conflictMessage = null;
            if (key == Keys.None)
            {
                return false;
            }

            foreach (HotkeyTarget builtinTarget in BuiltinHotkeyTargets)
            {
                if (builtinTarget == target)
                {
                    continue;
                }

                if (IsRgbOcrHotkeyTarget(target) && IsRgbOcrHotkeyTarget(builtinTarget))
                {
                    continue;
                }

                Keys builtinKey;
                uint builtinModifiers;
                GetCurrentHotkey(builtinTarget, out builtinKey, out builtinModifiers);
                if (builtinKey == key && builtinModifiers == modifiers)
                {
                    conflictMessage = $"이 단축키는 이미 '{GetHotkeyDisplayName(builtinTarget)}' 기능에서 사용 중입니다.";
                    return true;
                }
            }

            PromptItem duplicatePrompt = _prompts == null
                ? null
                : _prompts.FirstOrDefault(p =>
                    (target != HotkeyTarget.Prompt || p.Id != _currentItem?.Id) &&
                    p.Hotkey == key &&
                    p.HotkeyModifiers == modifiers);
            if (duplicatePrompt != null)
            {
                conflictMessage = $"이 단축키는 이미 '{duplicatePrompt.Title}' 프롬프트에서 사용 중입니다.";
                return true;
            }

            return false;
        }
        private bool TryGetExternalHotkeyConflict(Keys key, uint modifiers, out string conflictMessage)
        {
            conflictMessage = null;
            if (key == Keys.None)
            {
                return false;
            }

            if (TryGetWindowsShortcutConflict(key, modifiers, out conflictMessage))
            {
                return true;
            }

            if (!GlobalHotkey.IsHotKeyAvailable(this.Handle, modifiers, key))
            {
                conflictMessage = $"이 단축키({FormatHotkeyText(key, modifiers)})는 Windows 또는 다른 프로그램에서 이미 사용 중입니다.";
                return true;
            }

            return false;
        }

        private bool TryGetWindowsShortcutConflict(Keys key, uint modifiers, out string conflictMessage)
        {
            return WindowsShortcutPolicy.TryGetConflict(key, modifiers, out conflictMessage);
        }

        private static bool IsRgbOcrHotkeyTarget(HotkeyTarget target)
        {
            return target == HotkeyTarget.OcrRed ||
                   target == HotkeyTarget.OcrGreen ||
                   target == HotkeyTarget.OcrBlue;
        }
        private void UpdateHotkeyLabel(Label lbl, Keys key, uint modifiers)
        {
            if (lbl == null) return;
            lbl.ForeColor = System.Drawing.Color.Blue;
            lbl.Text = FormatHotkeyText(key, modifiers);
        }
        private string FormatHotkeyText(Keys key, uint modifiers)
        {
            return FollowingActionExecutionPlan.FormatShortcut(key, modifiers);
        }
        private Control GetHotkeyFeedbackControl(HotkeyTarget target)
        {
            switch (target)
            {
                case HotkeyTarget.Prompt:
                    return lblHotkeyDisplay;
                case HotkeyTarget.PostActionShortcut:
                    return label32;
                case HotkeyTarget.Stt:
                    return label28;
                case HotkeyTarget.AutoRun:
                    return lblAutoRunHotkeyDisplay;
                case HotkeyTarget.OcrRed:
                    return lblOcrHotkeyDisplayRed;
                case HotkeyTarget.OcrGreen:
                    return lblOcrHotkeyDisplayGreen;
                case HotkeyTarget.OcrBlue:
                    return lblOcrHotkeyDisplayBlue;
                case HotkeyTarget.OcrRoi:
                    return lblOcrHotkeyDisplayOCRROI;
                default:
                    return this;
            }
        }
        private string GetHotkeyDisplayName(HotkeyTarget target)
        {
            switch (target)
            {
                case HotkeyTarget.Prompt:
                    return "프롬프트 호출";
                case HotkeyTarget.PostActionShortcut:
                    return "작동 후 입력 단축키";
                case HotkeyTarget.Stt:
                    return "STT 호출";
                case HotkeyTarget.AutoRun:
                    return "자동선택";
                case HotkeyTarget.OcrRed:
                    return OcrPromptRouting.RedKeyword;
                case HotkeyTarget.OcrGreen:
                    return OcrPromptRouting.GreenKeyword;
                case HotkeyTarget.OcrBlue:
                    return OcrPromptRouting.BlueKeyword;
                case HotkeyTarget.OcrRoi:
                    return OcrPromptRouting.RoiKeyword;
                default:
                    return "단축키";
            }
        }
        private void GetCurrentHotkey(HotkeyTarget target, out Keys key, out uint modifiers)
        {
            switch (target)
            {
                case HotkeyTarget.Prompt:
                    key = _tempPromptKey;
                    modifiers = _tempPromptModifiers;
                    break;
                case HotkeyTarget.PostActionShortcut:
                    key = _tempPostActionKey;
                    modifiers = _tempPostActionModifiers;
                    break;
                case HotkeyTarget.Stt:
                    key = _tempSttKey;
                    modifiers = _tempSttModifiers;
                    break;
                case HotkeyTarget.AutoRun:
                    key = _tempAutoRunKey;
                    modifiers = _tempAutoRunModifiers;
                    break;
                case HotkeyTarget.OcrRed:
                    key = _tempOcrKey;
                    modifiers = _tempOcrModifiers;
                    break;
                case HotkeyTarget.OcrGreen:
                    key = _tempOcrGreenKey;
                    modifiers = _tempOcrGreenModifiers;
                    break;
                case HotkeyTarget.OcrBlue:
                    key = _tempOcrBlueKey;
                    modifiers = _tempOcrBlueModifiers;
                    break;
                case HotkeyTarget.OcrRoi:
                    key = _tempOcrRoiKey;
                    modifiers = _tempOcrRoiModifiers;
                    break;
                default:
                    key = Keys.None;
                    modifiers = 0;
                    break;
            }
        }
        private void SetCurrentHotkey(HotkeyTarget target, Keys key, uint modifiers)
        {
            switch (target)
            {
                case HotkeyTarget.Prompt:
                    _tempPromptKey = key;
                    _tempPromptModifiers = modifiers;
                    break;
                case HotkeyTarget.PostActionShortcut:
                    _tempPostActionKey = key;
                    _tempPostActionModifiers = modifiers;
                    break;
                case HotkeyTarget.Stt:
                    _tempSttKey = key;
                    _tempSttModifiers = modifiers;
                    break;
                case HotkeyTarget.AutoRun:
                    _tempAutoRunKey = key;
                    _tempAutoRunModifiers = modifiers;
                    break;
                case HotkeyTarget.OcrRed:
                    _tempOcrKey = key;
                    _tempOcrModifiers = modifiers;
                    break;
                case HotkeyTarget.OcrGreen:
                    _tempOcrGreenKey = key;
                    _tempOcrGreenModifiers = modifiers;
                    break;
                case HotkeyTarget.OcrBlue:
                    _tempOcrBlueKey = key;
                    _tempOcrBlueModifiers = modifiers;
                    break;
                case HotkeyTarget.OcrRoi:
                    _tempOcrRoiKey = key;
                    _tempOcrRoiModifiers = modifiers;
                    break;
            }
        }
        private void ClearHotkeyValidationMessage(HotkeyTarget target)
        {
            _hotkeyErrorProvider.SetError(GetHotkeyFeedbackControl(target), string.Empty);
        }
        private void ClearAllHotkeyValidationMessages()
        {
            foreach (HotkeyTarget target in Enum.GetValues(typeof(HotkeyTarget)))
            {
                ClearHotkeyValidationMessage(target);
            }
        }
        private void ShowHotkeyValidationMessage(HotkeyTarget target, string title, string message)
        {
            _hotkeyErrorProvider.SetError(GetHotkeyFeedbackControl(target), message);
            ShowHotkeyToolTip(target, title, message);
        }
        private void ShowHotkeyToolTip(HotkeyTarget target, string title, string message)
        {
            Control control = GetHotkeyFeedbackControl(target);
            _hotkeyWarningToolTip.ToolTipTitle = title;
            _hotkeyWarningToolTip.Show(message, control, 4, control.Height + 6, 5000);
        }
        private void ConfigureZOrderControls()
        {
            if (CmbZOrder == null)
            {
                return;
            }

            CmbZOrder.SelectedValueChanged += CmbZOrder_SelectedValueChanged;
        }

        private void LoadZOrderControls()
        {
            if (CmbZOrder == null)
            {
                return;
            }

            CmbZOrder.DataSource = ZOrderComboItems.ToList();
            CmbZOrder.DisplayMember = nameof(ZOrderComboItem.Label);
            CmbZOrder.ValueMember = nameof(ZOrderComboItem.Mode);
            CmbZOrder.SelectedValue = PopupUiStateService.Instance.GetZOrderMode();
        }

        private void CmbZOrder_SelectedValueChanged(object sender, EventArgs e)
        {
            if (_isLoading)
            {
                return;
            }

            PopupZOrderMode selectedMode;
            if (TryGetSelectedZOrderMode(out selectedMode))
            {
                PopupUiStateService.Instance.SetZOrderMode(selectedMode);
            }
        }

        private bool TryGetSelectedZOrderMode(out PopupZOrderMode selectedMode)
        {
            if (CmbZOrder.SelectedValue is PopupZOrderMode selectedValue)
            {
                selectedMode = selectedValue;
                return true;
            }

            if (CmbZOrder.SelectedItem is ZOrderComboItem selectedItem)
            {
                selectedMode = selectedItem.Mode;
                return true;
            }

            selectedMode = PopupZOrderMode.BehindActive;
            return false;
        }
        private void lbTools_SelectedIndexChanged(object sender, EventArgs e)
        {
            _currentTool = lbTools.SelectedItem as ToolItem;
            if (_currentTool != null)
            {
                txtToolName.Text = _currentTool.Name;
                txtToolDesc.Text = _currentTool.Description;
                txtToolParams.Text = _currentTool.ParametersJson;
                txtToolScript.Text = _currentTool.ScriptBody;
                _chkToolActive.Checked = _currentTool.IsActive;
                UpdateToolValidationStatus(_currentTool);
            }
        }

        private void ConfigureToolActivationControl()
        {
            _chkToolActive = new CheckBox
            {
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                Name = "chkToolActive",
                Text = "도구 활성화 (비활성 도구는 AI에 제공되지 않음)",
                UseVisualStyleBackColor = true
            };
            _lblToolValidation = new Label
            {
                AutoSize = true,
                Anchor = AnchorStyles.Left,
                ForeColor = Color.DimGray,
                Margin = new Padding(12, 6, 0, 0),
                Text = "저장 시 정의와 인자를 검증합니다."
            };
            var statusPanel = new FlowLayoutPanel
            {
                Dock = DockStyle.Fill,
                FlowDirection = FlowDirection.LeftToRight,
                WrapContents = false
            };
            statusPanel.Controls.Add(_chkToolActive);
            statusPanel.Controls.Add(_lblToolValidation);
            tableLayoutPanel21.Controls.Add(statusPanel, 1, 0);
        }

        private void btnNewTool_Click(object sender, EventArgs e)
        {
            _currentTool = new ToolItem();
            txtToolName.Text = "new_tool";
            txtToolDesc.Text = "";
            txtToolParams.Text = "{\n  \"type\": \"object\",\n  \"properties\": {\n  },\n  \"required\": []\n}";
            txtToolScript.Text = "// Write your script here\n// let args = JSON.parse(ArgsJson);";
            _chkToolActive.Checked = true;
            _lblToolValidation.ForeColor = Color.DimGray;
            _lblToolValidation.Text = "저장 시 정의와 인자를 검증합니다.";
            lbTools.SelectedItem = null;
        }
        private void btnDeleteTool_Click(object sender, EventArgs e)
        {
            if (_currentTool == null || !_tools.Contains(_currentTool)) return;
            if (DiagnosticMessageBox.Show($"'{_currentTool.Name}' 도구를 삭제하시겠습니까?", "확인", MessageBoxButtons.YesNo) == DialogResult.Yes)
            {
                _tools.Remove(_currentTool);
                _service.SaveTools(_tools);
                RefreshToolList();
            }
        }
        private void btnSaveTools_Click(object sender, EventArgs e)
        {
            string newName = txtToolName.Text.Trim();
            if (string.IsNullOrWhiteSpace(newName))
            {
                DiagnosticMessageBox.Show("도구 이름을 입력해야 합니다.", "오류");
                return;
            }
            if (_currentTool == null) { _currentTool = new ToolItem(); }
            bool isNewItem = !_tools.Any(t => t.Id == _currentTool.Id);
            if (_tools.Any(t => t.Id != _currentTool.Id && t.Name.Equals(newName, StringComparison.OrdinalIgnoreCase)))
            {
                DiagnosticMessageBox.Show($"'도구 이름'이 중복됩니다: {newName}", "오류");
                return;
            }
            _currentTool.Name = newName;
            _currentTool.Description = txtToolDesc.Text;
            _currentTool.ParametersJson = txtToolParams.Text;
            _currentTool.ScriptBody = txtToolScript.Text;
            _currentTool.IsActive = _chkToolActive.Checked;
            ToolDefinitionValidationResult validation =
                ToolDefinitionValidator.ApplyValidation(_currentTool);
            if (!validation.IsValid)
            {
                _chkToolActive.Checked = false;
            }

            if (isNewItem) { _tools.Add(_currentTool); }
            _service.SaveTools(_tools);
            RefreshToolList();
            UpdateToolValidationStatus(_currentTool);
            if (!validation.IsValid)
            {
                DiagnosticMessageBox.Show(
                    "도구 정의가 올바르지 않아 비활성 상태로 격리했습니다.\n\n" +
                    validation.ErrorMessage,
                    "도구 검증 오류",
                    MessageBoxButtons.OK,
                    MessageBoxIcon.Warning);
                return;
            }

            DiagnosticMessageBox.Show("도구가 저장되었습니다.", "성공");
        }

        private void UpdateToolValidationStatus(ToolItem tool)
        {
            if (_lblToolValidation == null)
            {
                return;
            }

            ToolDefinitionValidationResult validation =
                ToolDefinitionValidator.ValidateDefinition(tool);
            _lblToolValidation.ForeColor = validation.IsValid
                ? Color.ForestGreen
                : Color.Firebrick;
            _lblToolValidation.Text = validation.IsValid
                ? "정의 검증 통과"
                : "격리됨: " + validation.ErrorMessage;
        }
        private void button5_Click(object sender, EventArgs e)
        {
            if (DiagnosticMessageBox.Show("누락되었거나 변경된 기본 도구를 복원하시겠습니까?", "기본 도구 복원", MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes)
            {
                return;
            }

            _service.RestoreDefaultTools(out int addedCount, out int updatedCount);
            _tools = _service.LoadTools();
            _currentTool = null;
            RefreshToolList();

            DiagnosticMessageBox.Show($"기본 도구 복원이 완료되었습니다.\n추가: {addedCount}\n수정: {updatedCount}", "완료");
        }
        private void RefreshToolList()
        {
            if (lbTools == null) return;
            lbTools.DataSource = null;
            lbTools.DataSource = _tools;
            lbTools.DisplayMember = "Name";
            if (_currentTool != null && _tools.Contains(_currentTool)) { lbTools.SelectedItem = _currentTool; }
            else if (_tools.Any()) { lbTools.SelectedIndex = 0; }
        }
        private void btnOpenGuide_Click(object sender, EventArgs e)
        {
            using (var guide = new GuideForm())
            {
                guide.ShowDialog(this);
            }
        }
    }
}
