using System;
using System.Threading.Tasks;
using System.Collections.Generic;

namespace LMReplacer
{
    internal interface IMainPanelViewActions
    {
        bool IsPinned { get; }
        bool IsLayoutLocked { get; }

        void BeginMoveControlPanel();
        void BeginSelectOverlayCaptureArea(CaptureOverlayColor color);
        Task TogglePinnedAsync();
        void ToggleLayoutLock();
        void RequestClose(bool applicationShutdown = false);
        Task CopyLastSessionLogAsync();
        Task RunOcrAsync();
        Task RunOcrAsync(CaptureOverlayColor color);
        Task RunAutoPromptAsync();
        Task ToggleRecordingAsync();
        void OpenSettings();
        void EditPrompt(Guid promptId);
        Task RunManualPromptAsync(string promptId);
        void ManualPromptSelectionChanged(int promptIndex, string promptId);
        void UpdateMenuLayout(List<MainPanelMenuButton> order, List<MainPanelDetachedButton> detachedButtons);
        void SetLeftClickThrough(MainPanelMenuButton button, bool enabled);
        void SetMenuButtonAppearance(MainPanelButtonAppearance appearance);
        void SetMenuButtonVisible(MainPanelMenuButton button, bool visible, MainPanelDetachedButton placement = null);
    }
}
