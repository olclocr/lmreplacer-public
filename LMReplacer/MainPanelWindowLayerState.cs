namespace LMReplacer
{
    internal enum MainPanelWindowLayerMode
    {
        Topmost,
        NotTopmost,
        NotTopmostBehindAnchor,
        HiddenWithPinnedTarget
    }

    internal enum PinnedTargetWindowState
    {
        Invalid,
        Selected,
        Unselected,
        NotOnCurrentDesktop,
        Minimized
    }
}
