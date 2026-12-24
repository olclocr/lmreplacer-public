using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Windows.Forms;

namespace LMReplacer
{
    internal interface IMainPanelWindowLayerHost
    {
        IEnumerable<Form> GetManagedFormsForWindowLayer();

        void ShowManagedFormForWindowLayer(Form form);
    }

    internal sealed class MainPanelWindowLayerController
    {
        private readonly MainPanelPinnedTargetResolver _pinnedTargetResolver;

        private bool _isPolicyInitialized;
        private MainPanelWindowLayerMode _lastAppliedMode = MainPanelWindowLayerMode.Topmost;
        private IntPtr _lastAppliedAnchorHandle;
        private bool _managedFormsHiddenForPinnedTarget;
        private bool _isSuspendedForPinnedMinimize;
        private bool _isSuspendedForSettingsForm;
        private bool _isSuspendedForPopupForm;

        public MainPanelWindowLayerController(MainPanelPinnedTargetResolver pinnedTargetResolver)
        {
            _pinnedTargetResolver = pinnedTargetResolver ?? throw new ArgumentNullException(nameof(pinnedTargetResolver));
        }

        public bool IsSuspendedForForegroundForm
        {
            get { return _isSuspendedForSettingsForm || _isSuspendedForPopupForm; }
        }

        public void Apply(
            MainPanelSettings settings,
            bool isPinned,
            MainPanelExternalTargetContext lastExternalTarget,
            IMainPanelWindowLayerHost host)
        {
            if (host == null) throw new ArgumentNullException(nameof(host));
            if (IsSuspendedForForegroundForm) return;

            MainPanelWindowLayerMode desiredMode = MainPanelWindowLayerMode.Topmost;
            IntPtr desiredAnchorHandle = IntPtr.Zero;
            IntPtr placementAnchorHandle = IntPtr.Zero;
            bool suspendAfterApply = false;

            if (!isPinned)
            {
                ClearPinnedMinimizeSuspension();
            }
            else if (_isSuspendedForPinnedMinimize && !TryResumeAfterPinnedMinimize(settings))
            {
                return;
            }

            if (isPinned)
            {
                IntPtr targetHandle;
                IntPtr foregroundWindow;
                switch (_pinnedTargetResolver.Resolve(settings, lastExternalTarget, out targetHandle, out foregroundWindow))
                {
                    case PinnedTargetWindowState.Selected:
                        desiredAnchorHandle = targetHandle;
                        desiredMode = MainPanelWindowLayerMode.Topmost;
                        break;
                    case PinnedTargetWindowState.Unselected:
                        desiredAnchorHandle = targetHandle;
                        placementAnchorHandle = WindowManager.FindNearestExternalNormalWindowAboveTargetGroup(targetHandle);
                        desiredMode = placementAnchorHandle == IntPtr.Zero
                            ? MainPanelWindowLayerMode.NotTopmost
                            : MainPanelWindowLayerMode.NotTopmostBehindAnchor;
                        break;
                    case PinnedTargetWindowState.Minimized:
                        desiredMode = MainPanelWindowLayerMode.HiddenWithPinnedTarget;
                        desiredAnchorHandle = targetHandle;
                        suspendAfterApply = true;
                        break;
                    case PinnedTargetWindowState.NotOnCurrentDesktop:
                        desiredMode = MainPanelWindowLayerMode.HiddenWithPinnedTarget;
                        desiredAnchorHandle = targetHandle;
                        break;
                }
            }

            IntPtr layerAnchorHandle = desiredMode == MainPanelWindowLayerMode.NotTopmostBehindAnchor
                ? placementAnchorHandle
                : desiredAnchorHandle;
            bool shouldRefreshEvenIfSame =
                desiredMode == MainPanelWindowLayerMode.NotTopmost ||
                (desiredMode == MainPanelWindowLayerMode.HiddenWithPinnedTarget && HasVisibleManagedForm(host)) ||
                (desiredMode == MainPanelWindowLayerMode.NotTopmostBehindAnchor && IsCurrentProcessForeground());
            if (!shouldRefreshEvenIfSame &&
                _isPolicyInitialized &&
                _lastAppliedMode == desiredMode &&
                _lastAppliedAnchorHandle == layerAnchorHandle &&
                HaveManagedFormsRetainedLayer(host, desiredMode))
            {
                if (suspendAfterApply) _isSuspendedForPinnedMinimize = true;
                return;
            }

            IntPtr formAnchorHandle = desiredMode == MainPanelWindowLayerMode.NotTopmostBehindAnchor
                ? placementAnchorHandle
                : desiredAnchorHandle;
            foreach (Form form in host.GetManagedFormsForWindowLayer())
            {
                ApplyToForm(form, desiredMode, formAnchorHandle, host);
            }

            if (desiredMode == MainPanelWindowLayerMode.Topmost) BringManagedFormsToFront(host);

            _lastAppliedMode = desiredMode;
            _lastAppliedAnchorHandle = layerAnchorHandle;
            _isPolicyInitialized = true;
            if (suspendAfterApply) _isSuspendedForPinnedMinimize = true;
        }

        public bool TryRestoreMinimizedPinnedTarget(MainPanelSettings settings, MainPanelExternalTargetContext lastExternalTarget)
        {
            IntPtr targetHandle;
            IntPtr foregroundWindow;
            if (_pinnedTargetResolver.Resolve(settings, lastExternalTarget, out targetHandle, out foregroundWindow) != PinnedTargetWindowState.Minimized ||
                targetHandle == IntPtr.Zero) return false;

            _pinnedTargetResolver.Cache(targetHandle);
            if (!WindowManager.TryRestoreForegroundWindow(targetHandle, IntPtr.Zero)) return false;

            ClearPinnedMinimizeSuspension();
            Invalidate();
            return true;
        }

        public void SuspendForSettingsForm()
        {
            _isSuspendedForSettingsForm = true;
        }

        public void SuspendForPopupForm()
        {
            _isSuspendedForPopupForm = true;
        }

        public bool ResumeAfterSettingsForm()
        {
            bool wasSuspended = _isSuspendedForSettingsForm;
            _isSuspendedForSettingsForm = false;
            return wasSuspended && !IsSuspendedForForegroundForm;
        }

        public bool ResumeAfterPopupForm()
        {
            bool wasSuspended = _isSuspendedForPopupForm;
            _isSuspendedForPopupForm = false;
            return wasSuspended && !IsSuspendedForForegroundForm;
        }

        public void ReleaseManagedFormsForForegroundForm(IMainPanelWindowLayerHost host)
        {
            if (host == null) throw new ArgumentNullException(nameof(host));
            foreach (Form form in host.GetManagedFormsForWindowLayer())
            {
                if (form != null && !form.IsDisposed && form.IsHandleCreated)
                {
                    WindowManager.SetNotTopmost(form.Handle, preserveOwnerZOrder: true);
                }
            }

            Invalidate();
        }

        public void Invalidate()
        {
            _isPolicyInitialized = false;
            _lastAppliedMode = MainPanelWindowLayerMode.Topmost;
            _lastAppliedAnchorHandle = IntPtr.Zero;
        }

        private bool TryResumeAfterPinnedMinimize(MainPanelSettings settings)
        {
            if (settings == null || string.IsNullOrWhiteSpace(settings.PinnedTargetProcessName))
            {
                ClearPinnedMinimizeSuspension();
                Invalidate();
                return true;
            }

            IntPtr foregroundWindow = WindowManager.GetTopLevelWindow(WindowManager.GetForegroundWindow());
            if (foregroundWindow == IntPtr.Zero ||
                WindowManager.GetWindowProcessId(foregroundWindow) == Process.GetCurrentProcess().Id ||
                WindowManager.IsIconic(foregroundWindow) ||
                !WindowManager.IsWindowAvailableOnCurrentDesktop(foregroundWindow) ||
                !WindowManager.TryGetWindowIdentity(foregroundWindow, out string processName, out _)) return false;

            if (!string.Equals(processName, settings.PinnedTargetProcessName.Trim(), StringComparison.OrdinalIgnoreCase)) return false;

            _pinnedTargetResolver.Cache(foregroundWindow);
            ClearPinnedMinimizeSuspension();
            Invalidate();
            return true;
        }

        private void ClearPinnedMinimizeSuspension()
        {
            _isSuspendedForPinnedMinimize = false;
        }

        private void ApplyToForm(Form form, MainPanelWindowLayerMode mode, IntPtr anchorHandle, IMainPanelWindowLayerHost host)
        {
            if (form == null || form.IsDisposed || !form.IsHandleCreated) return;

            // Caption windows are owned by button windows. Preserve owner order when changing
            // their layers so an owned window cannot undo its button's topmost placement.
            switch (mode)
            {
                case MainPanelWindowLayerMode.HiddenWithPinnedTarget:
                    WindowManager.SetNotTopmost(form.Handle, preserveOwnerZOrder: true);
                    if (form.Visible) form.Hide();
                    _managedFormsHiddenForPinnedTarget = true;
                    return;
                case MainPanelWindowLayerMode.NotTopmostBehindAnchor:
                    RestoreManagedForm(form, anchorHandle, host);
                    WindowManager.SetNotTopmost(form.Handle, preserveOwnerZOrder: true);
                    WindowManager.MoveWindowBehind(form.Handle, anchorHandle);
                    return;
                case MainPanelWindowLayerMode.NotTopmost:
                    RestoreManagedForm(form, anchorHandle, host);
                    WindowManager.SetNotTopmost(form.Handle, preserveOwnerZOrder: true);
                    return;
                default:
                    RestoreManagedForm(form, anchorHandle, host);
                    WindowManager.SetTopmost(form.Handle, preserveOwnerZOrder: true);
                    return;
            }
        }

        private void RestoreManagedForm(Form form, IntPtr referenceHandle, IMainPanelWindowLayerHost host)
        {
            if (_managedFormsHiddenForPinnedTarget) host.ShowManagedFormForWindowLayer(form);
            if (form.Visible && form.WindowState == FormWindowState.Minimized) form.WindowState = FormWindowState.Normal;
            if (referenceHandle != IntPtr.Zero && form.Visible && form.IsHandleCreated)
            {
                WindowManager.TryMoveWindowToMatchDesktop(form.Handle, referenceHandle);
            }

            if (_managedFormsHiddenForPinnedTarget && AreManagedFormsRestored(host))
            {
                _managedFormsHiddenForPinnedTarget = false;
            }
        }

        private static bool HaveManagedFormsRetainedLayer(IMainPanelWindowLayerHost host, MainPanelWindowLayerMode mode)
        {
            bool topmost = mode == MainPanelWindowLayerMode.Topmost;
            foreach (Form form in host.GetManagedFormsForWindowLayer())
            {
                if (form != null && !form.IsDisposed && form.IsHandleCreated &&
                    WindowManager.IsWindowTopmost(form.Handle) != topmost) return false;
            }

            return true;
        }

        private static bool HasVisibleManagedForm(IMainPanelWindowLayerHost host)
        {
            foreach (Form form in host.GetManagedFormsForWindowLayer())
            {
                if (form != null && !form.IsDisposed && form.Visible) return true;
            }

            return false;
        }

        private static bool AreManagedFormsRestored(IMainPanelWindowLayerHost host)
        {
            foreach (Form form in host.GetManagedFormsForWindowLayer())
            {
                if (form != null && !form.IsDisposed && !form.Visible) return false;
            }

            return true;
        }

        private static void BringManagedFormsToFront(IMainPanelWindowLayerHost host)
        {
            foreach (Form form in host.GetManagedFormsForWindowLayer())
            {
                if (form != null && !form.IsDisposed && form.Visible) form.BringToFront();
            }
        }

        private static bool IsCurrentProcessForeground()
        {
            IntPtr foregroundWindow = WindowManager.GetForegroundWindow();
            return foregroundWindow != IntPtr.Zero &&
                   WindowManager.GetWindowProcessId(foregroundWindow) == Process.GetCurrentProcess().Id;
        }
    }
}
