using System;
using System.Collections.Generic;
using System.Linq;
using System.Windows.Forms;
using Newtonsoft.Json;

namespace LMReplacer
{
    public partial class SettingForm
    {
        private const string GlobalSystemPromptLabel = "(전역 기본값)";
        private const string NewSystemPromptLabel = "신규";
        private const string LegacySystemPromptLabel = "(개별 시스템 프롬프트)";
        private List<SystemPromptPreset> _systemPromptPresets = new List<SystemPromptPreset>();
        private string _baseSystemPrompt = string.Empty;
        private string _systemPromptCatalogError;

        private void InitializeSystemPromptControls()
        {
            cmbSysselect.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbsyssettingselect.DropDownStyle = ComboBoxStyle.DropDownList;
            cmbsyssettingselect.SelectedIndexChanged += (s, e) => LoadSystemPromptEditor();
            btnsyssave.Click += SaveSystemPrompt_Click;
            btnsysdelete.Click += DeleteSystemPrompt_Click;
        }

        private void LoadSystemPromptSettings(ServerSettings settings)
        {
            _baseSystemPrompt = settings.BaseSystemPrompt ?? string.Empty;
            _systemPromptPresets = JsonConvert.DeserializeObject<List<SystemPromptPreset>>(
                JsonConvert.SerializeObject(settings.SystemPrompts)) ?? new List<SystemPromptPreset>();
            _systemPromptCatalogError = null;
            try { SystemPromptCatalog.Validate(_systemPromptPresets); }
            catch (ArgumentException ex)
            {
                _systemPromptCatalogError = ex.Message;
                LoggingService.AppendToLog("System prompt catalog invalid", ex.ToString());
                DiagnosticMessageBox.Show("시스템 프롬프트 목록을 읽을 수 없습니다: " + ex.Message, "설정 오류", exception: ex);
            }
            cmbSysselect.Enabled = cmbsyssettingselect.Enabled = txtsysname.Enabled =
                txtBaseSystemPrompt.Enabled = btnsyssave.Enabled = btnsysdelete.Enabled = _systemPromptCatalogError == null;
            if (_systemPromptCatalogError != null)
            {
                txtBaseSystemPrompt.Text = _baseSystemPrompt;
                return;
            }
            RefreshSystemPromptLists(null);
        }

        private void RefreshSystemPromptLists(Guid? editorId)
        {
            cmbsyssettingselect.Items.Clear();
            cmbsyssettingselect.Items.Add(GlobalSystemPromptLabel);
            cmbsyssettingselect.Items.Add(NewSystemPromptLabel);
            cmbsyssettingselect.Items.AddRange(_systemPromptPresets.Cast<object>().ToArray());
            cmbsyssettingselect.SelectedItem = _systemPromptPresets.FirstOrDefault(p => p.Id == editorId);
            if (cmbsyssettingselect.SelectedIndex < 0) cmbsyssettingselect.SelectedIndex = 0;
            LoadSystemPromptSelection();
        }

        private void LoadSystemPromptEditor()
        {
            var preset = cmbsyssettingselect.SelectedItem as SystemPromptPreset;
            bool isGlobal = Equals(cmbsyssettingselect.SelectedItem, GlobalSystemPromptLabel);
            txtsysname.ReadOnly = isGlobal;
            txtsysname.Text = isGlobal ? "전역 기본값" : preset?.Name ?? string.Empty;
            txtBaseSystemPrompt.Text = isGlobal ? _baseSystemPrompt : preset?.Content ?? string.Empty;
            btnsysdelete.Enabled = preset != null;
        }

        private string GetBaseSystemPromptToSave()
        {
            if (_systemPromptCatalogError != null) return _baseSystemPrompt;
            return Equals(cmbsyssettingselect.SelectedItem, GlobalSystemPromptLabel)
                ? txtBaseSystemPrompt.Text : _baseSystemPrompt;
        }

        private void LoadSystemPromptSelection()
        {
            if (_systemPromptCatalogError != null) return;
            cmbSysselect.Items.Clear();
            cmbSysselect.Items.Add(GlobalSystemPromptLabel);
            cmbSysselect.Items.AddRange(_systemPromptPresets.Cast<object>().ToArray());
            if (_currentItem?.SystemPromptId != null)
            {
                var selected = _systemPromptPresets.FirstOrDefault(p => p.Id == _currentItem.SystemPromptId);
                if (selected == null)
                {
                    selected = new SystemPromptPreset { Id = _currentItem.SystemPromptId.Value, Name = "(연결된 시스템 프롬프트 누락)" };
                    cmbSysselect.Items.Add(selected);
                }
                cmbSysselect.SelectedItem = selected;
            }
            else if (!string.IsNullOrWhiteSpace(_currentItem?.SystemPrompt))
            {
                cmbSysselect.Items.Add(LegacySystemPromptLabel);
                cmbSysselect.SelectedItem = LegacySystemPromptLabel;
            }
            else cmbSysselect.SelectedIndex = 0;
        }

        private bool ApplySystemPromptSelection()
        {
            if (_systemPromptCatalogError != null) return true; // Retain the saved link until the catalog is repaired.
            var preset = cmbSysselect.SelectedItem as SystemPromptPreset;
            if (preset != null && !_systemPromptPresets.Any(p => p.Id == preset.Id))
            {
                DiagnosticMessageBox.Show("연결된 시스템 프롬프트가 없습니다. 다시 선택해 주세요.", "저장 실패");
                return false;
            }
            _currentItem.SystemPromptId = preset?.Id;
            if (preset != null) _currentItem.SystemPrompt = preset.Content;
            else if (!Equals(cmbSysselect.SelectedItem, LegacySystemPromptLabel)) _currentItem.SystemPrompt = string.Empty;
            return true;
        }

        private void PersistSystemPromptCatalog(List<SystemPromptPreset> presets, string basePrompt)
        {
            SystemPromptCatalog.Validate(presets);
            var settings = JsonConvert.DeserializeObject<ServerSettings>(
                JsonConvert.SerializeObject(_service.LoadServerSettings()));
            settings.SystemPrompts = presets;
            settings.BaseSystemPrompt = basePrompt;
            _service.SaveServerSettings(settings);
            _systemPromptPresets = presets;
            _baseSystemPrompt = basePrompt;
            ServerSettingsSaved?.Invoke(this, EventArgs.Empty);
        }

        private void SaveSystemPrompt_Click(object sender, EventArgs e)
        {
            try
            {
                if (Equals(cmbsyssettingselect.SelectedItem, GlobalSystemPromptLabel))
                {
                    PersistSystemPromptCatalog(_systemPromptPresets, txtBaseSystemPrompt.Text);
                    DiagnosticMessageBox.Show("전역 기본 시스템 프롬프트가 저장되었습니다.", "저장");
                    return;
                }
                var selected = cmbsyssettingselect.SelectedItem as SystemPromptPreset;
                var presets = SystemPromptCatalog.Save(_systemPromptPresets, selected?.Id, txtsysname.Text, txtBaseSystemPrompt.Text);
                var updated = presets.Single(p => p.Name == txtsysname.Text.Trim());
                object taskSelection = cmbSysselect.SelectedItem;
                PersistSystemPromptCatalog(presets, _baseSystemPrompt);
                RefreshSystemPromptLists(updated.Id);
                var taskPreset = taskSelection as SystemPromptPreset;
                if (taskPreset != null)
                    cmbSysselect.SelectedItem = _systemPromptPresets.FirstOrDefault(p => p.Id == taskPreset.Id);
                else if (cmbSysselect.Items.Contains(taskSelection)) cmbSysselect.SelectedItem = taskSelection;
                DiagnosticMessageBox.Show("시스템 프롬프트가 저장되었습니다. 연결된 작업에도 적용됩니다.", "저장");
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("System prompt save failed", ex.ToString());
                DiagnosticMessageBox.Show("시스템 프롬프트 저장 실패: " + ex.Message, "저장 실패", exception: ex);
            }
        }

        private void DeleteSystemPrompt_Click(object sender, EventArgs e)
        {
            var selected = cmbsyssettingselect.SelectedItem as SystemPromptPreset;
            if (selected == null) return;
            try
            {
                var remaining = SystemPromptCatalog.Delete(_systemPromptPresets, selected.Id, _prompts);
                if (DiagnosticMessageBox.Show("'" + selected.Name + "' 시스템 프롬프트를 삭제하시겠습니까?", "삭제 확인",
                    MessageBoxButtons.YesNo, MessageBoxIcon.Question) != DialogResult.Yes) return;
                PersistSystemPromptCatalog(remaining, _baseSystemPrompt);
                RefreshSystemPromptLists(null);
            }
            catch (Exception ex)
            {
                LoggingService.AppendToLog("System prompt delete failed", ex.ToString());
                DiagnosticMessageBox.Show("시스템 프롬프트 삭제 실패: " + ex.Message, "삭제 실패", exception: ex);
            }
        }
    }
}
