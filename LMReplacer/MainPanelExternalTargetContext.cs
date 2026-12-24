using System;

namespace LMReplacer
{
    internal sealed class MainPanelExternalTargetContext
    {
        public MainPanelExternalTargetContext(IntPtr windowHandle, IntPtr focusedControlHandle)
        {
            WindowHandle = windowHandle;
            FocusedControlHandle = focusedControlHandle;
        }

        public IntPtr WindowHandle { get; }

        public IntPtr FocusedControlHandle { get; }

        public bool IsEmpty
        {
            get { return WindowHandle == IntPtr.Zero; }
        }

        public MainPanelExternalTargetContext Clone()
        {
            return new MainPanelExternalTargetContext(WindowHandle, FocusedControlHandle);
        }
    }
}
