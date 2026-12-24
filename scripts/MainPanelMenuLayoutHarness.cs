using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Diagnostics;
using System.Threading;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading.Tasks;
using System.Windows.Forms;
using LMReplacer;

// Link production views; the action boundary records calls without OCR/STT/network execution.
internal static class MainPanelMenuLayoutHarness
{
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static int checks;
    [DllImport("user32.dll")] private static extern bool IsWindowVisible(IntPtr window);
    [DllImport("user32.dll")] private static extern int GetWindowLong(IntPtr handle, int index);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int GetClassName(IntPtr handle, System.Text.StringBuilder value, int maximum);
    [DllImport("user32.dll")] private static extern IntPtr WindowFromPoint(Point point);
    [DllImport("user32.dll")] private static extern IntPtr SendMessage(IntPtr h, int m, IntPtr w, IntPtr l);
    [DllImport("user32.dll")] private static extern bool GetWindowDisplayAffinity(IntPtr window, out uint affinity);
    [DllImport("user32.dll", SetLastError = true)] private static extern bool SetWindowDisplayAffinity(IntPtr window, uint affinity);
    private static T Field<T>(object obj, string name) => (T)obj.GetType().GetField(name, All).GetValue(obj);
    private static object Call(object obj, string name, params object[] args)
    {
        try { return obj.GetType().GetMethod(name, All).Invoke(obj, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static void Check(bool condition, string name)
    {
        if (!condition) throw new Exception(name);
        checks++;
    }
    private static object Entry(MainPanelControlForm panel, MainPanelMenuButton id) => Field<IDictionary>(panel, "_menuEntries")[id];
    private static Control Host(MainPanelControlForm panel, MainPanelMenuButton id) => Field<Panel>(Entry(panel, id), "Host");
    private static Control Grip(MainPanelControlForm panel, MainPanelMenuButton id) => Field<Button>(Entry(panel, id), "Grip");
    private static Form Window(MainPanelControlForm panel, MainPanelMenuButton id) => Host(panel, id).FindForm();
    private static void BeginDrag(MainPanelControlForm panel, MainPanelMenuButton id)
    {
        var grip = Grip(panel, id);
        Call(grip, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, grip.Width / 2, grip.Height / 2, 0));
    }
    private static void MoveWindow(MainPanelControlForm panel, MainPanelMenuButton id, Point location, bool drop = true)
    {
        var window = Window(panel, id);
        BeginDrag(panel, id);
        Point start = Field<Point>(panel, "_dragStart");
        Point end = new Point(start.X + location.X - window.Left, start.Y + location.Y - window.Top);
        Call(panel, "MoveMenuDrag", end);
        if (drop) Call(panel, "EndMenuDrag", end);
        Application.DoEvents();
    }

    private static void PublishTargetInfo(string path, IEnumerable<string> values)
    {
        string pending = path + ".ready";
        File.WriteAllLines(pending, values);
        File.Move(pending, path);
    }

    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            if (args.Length == 2 && args[0] == "--click-target") return ClickTarget(args[1]);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException);
            Application.EnableVisualStyles();
            Model();
            using (var actions = new ActionBoundary())
            using (var panel = new MainPanelControlForm(actions))
            {
                actions.Panel = panel;
                panel.Location = new Point(400, 100);
                panel.Width = 180;
                panel.MenuWindowsChanged += (s, e) =>
                {
                    foreach (var form in panel.GetDetachedMenuForms())
                        if (!form.Visible) form.Show(panel);
                };
                panel.Show();
                actions.Apply();
                Application.DoEvents();
                var windows = panel.GetDetachedMenuForms().ToArray();
                Check(windows.Length == 8 && windows.All(form => form != panel && form.Visible), "Every action starts in an independent window even while locked");
                Check(panel.Height == 54 && windows[0].Top == panel.Bottom, "Header stays separate with initial button stack below it");
                Check(windows.All(form => SendMessage(form.Handle, 0x0021, IntPtr.Zero, IntPtr.Zero).ToInt32() == 3), "Button windows reject activation");
                foreach (bool pinned in new[] { false, true })
                foreach (bool locked in new[] { false, true })
                {
                    actions.Settings.CapturePanelPinned = pinned;
                    actions.Settings.LayoutLocked = locked;
                    actions.Apply();
                    Check(Grip(panel, MainPanelMenuButton.Ocr).Visible == !locked
                        && Field<Button>(panel, "_btnMove").Visible == !locked, "Global dock controls all grips independently of target pin");
                    int hit = (int)Call(panel, "GetResizeHitFromControl", Host(panel, MainPanelMenuButton.Ocr), Point.Empty);
                    Check((hit == WindowManager.HTCLIENT) == locked, "Floating button resize follows global dock");
                }
                actions.Settings.LayoutLocked = true;
                actions.Apply();
                var before = windows.Select(form => form.Bounds).ToArray();
                Field<Button>(panel, "_btnDockToggle").PerformClick();
                Check(!actions.IsLayoutLocked && windows.Select(form => form.Bounds).SequenceEqual(before), "Unlock preserves all independent bounds");
                Check(Host(panel, MainPanelMenuButton.Ocr).Controls.Cast<Control>().OfType<Button>()
                    .All(button => button.Text != "\u2693"), "No per-button dock control remains");
                var moveGrip = Grip(panel, MainPanelMenuButton.Ocr);
                Check((int)Call(panel, "GetResizeHitFromControl", moveGrip, new Point(moveGrip.Width - 1, moveGrip.Height / 2)) == WindowManager.HTRIGHT,
                    "Right resize edge remains available over movement grip");
                Magnet(panel, actions);
                GroupDrag(panel, actions);
                DragLifecycle(panel, actions);
                Resize(panel, actions);
                Restore(panel, actions);
                ContextMenus(panel, actions);
                ContextPlacement(panel, actions);
                Prompts(panel, actions, args[0]);
                PromptContextMenus(panel, actions);
                Field<Button>(panel, "_btnDockToggle").PerformClick();
                before = panel.GetDetachedMenuForms().Select(form => form.Bounds).ToArray();
                BeginDrag(panel, MainPanelMenuButton.Ocr);
                Check(Field<object>(panel, "_dragEntry") == null, "Locked buttons reject drag");
                actions.Settings.CapturePanelPinned = !actions.Settings.CapturePanelPinned;
                actions.Apply();
                Check(before.SequenceEqual(panel.GetDetachedMenuForms().Select(form => form.Bounds)), "Pinning does not combine or move windows");
                Check(actions.Executions == 1, "Layout actions never execute a content action");
                ClickThrough(panel, actions, args[0]);
                HoverBorders(panel, args[0]);
                Appearance(panel, actions, args[0]);
                using (var bitmap = new Bitmap(panel.Width, panel.Height))
                {
                    panel.DrawToBitmap(bitmap, panel.ClientRectangle);
                    bitmap.Save(Path.Combine(args[0], "menu-layout-preview.png"));
                }
                var all = panel.GetMenuForms().ToArray();
                panel.Dispose();
                Check(all.All(form => form.IsDisposed), "Panel disposes all button and overflow windows");
                Icons(actions, args[0]);
            }
            Console.WriteLine("Magnetic menu behavior passed: " + checks + " checks.");
            return 0;
        }
        catch (Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }

    private static void Magnet(MainPanelControlForm panel, ActionBoundary actions)
    {
        var upper = Window(panel, MainPanelMenuButton.Stt);
        var lower = Window(panel, MainPanelMenuButton.Ocr);
        upper.Bounds = new Rectangle(650, 120, 160, 42);
        lower.Bounds = new Rectangle(300, 600, 90, 30);
        foreach (var offset in new[] { new Point(10, 0), new Point(6, 8), new Point(-6, -8), Point.Empty })
        {
            Rectangle desired = new Rectangle(upper.Left + offset.X, upper.Bottom + offset.Y, 90, 30);
            var actual = (Rectangle)Call(panel, "GetMagneticBounds", lower, desired);
            Check(actual == new Rectangle(upper.Left, upper.Bottom, upper.Width, upper.Height), "Circle boundary <=10 snaps and matches upper size: " + offset);
        }
        foreach (var offset in new[] { new Point(11, 0), new Point(8, 8), new Point(0, -11) })
        {
            var desired = new Rectangle(upper.Left + offset.X, upper.Bottom + offset.Y, 90, 30);
            Check((Rectangle)Call(panel, "GetMagneticBounds", lower, desired) == desired, "Outside 10px circle does not snap: " + offset);
        }
        Rectangle originalUpper = upper.Bounds;
        int commits = actions.Commits;
        MoveWindow(panel, MainPanelMenuButton.Ocr, new Point(upper.Left + 6, upper.Bottom + 8), false);
        Check(lower.Bounds == new Rectangle(upper.Left, upper.Bottom, upper.Width, upper.Height)
            && upper.Bounds == originalUpper && actions.Commits == commits, "Real drag snaps lower only without saving early");
        Call(panel, "EndMenuDrag", Field<Point>(panel, "_dragStart") + new Size(356, -430));
        // Use a second concrete drop to verify persistence without depending on grip's changed screen position.
        MoveWindow(panel, MainPanelMenuButton.Ocr, new Point(300, 550));
        MoveWindow(panel, MainPanelMenuButton.Ocr, new Point(upper.Left + 6, upper.Bottom + 8));
        var saved = actions.Settings.DetachedButtons.Single(item => item.Button == MainPanelMenuButton.Ocr);
        Check(saved.X == upper.Left && saved.Y == upper.Bottom && saved.Width == upper.Width && saved.Height == upper.Height, "Drop persists snapped position and both dimensions");
        var headerSnap = (Rectangle)Call(panel, "GetMagneticBounds", lower, new Rectangle(panel.Left, panel.Bottom + 5, 90, 31));
        Check(headerSnap.Location == new Point(panel.Left, panel.Bottom) && headerSnap.Width == panel.Width && headerSnap.Height == 31, "Header anchor copies width and retains button height");
    }

    private static void GroupDrag(MainPanelControlForm panel, ActionBoundary actions)
    {
        var upper = Window(panel, MainPanelMenuButton.Stt);
        var middle = Window(panel, MainPanelMenuButton.Ocr);
        var bottom = Window(panel, MainPanelMenuButton.Settings);
        var unrelated = Window(panel, MainPanelMenuButton.Red);
        foreach (var window in panel.GetDetachedMenuForms()) window.Location = new Point(50, 750);
        upper.Bounds = new Rectangle(600, 130, 150, 32);
        middle.Bounds = new Rectangle(600, 162, 150, 32);
        bottom.Bounds = new Rectangle(600, 194, 150, 32);
        Rectangle other = unrelated.Bounds;
        int commits = actions.Commits;
        MoveWindow(panel, MainPanelMenuButton.Stt, new Point(720, 230));
        Check(upper.Location == new Point(720, 230) && middle.Location == new Point(720, 262)
            && bottom.Location == new Point(720, 294), "Dragging the upper grip moves the full magnetic chain");
        Check(unrelated.Bounds == other && actions.Commits == commits + 1, "Group drag leaves unrelated buttons fixed and saves once");
        Check(new[] { MainPanelMenuButton.Stt, MainPanelMenuButton.Ocr, MainPanelMenuButton.Settings }.All(id =>
        {
            var saved = actions.Settings.DetachedButtons.Single(item => item.Button == id);
            var window = Window(panel, id);
            return saved.X == window.Left && saved.Y == window.Top && saved.Width == window.Width && saved.Height == window.Height;
        }), "Every moved member persists position and size");

        Rectangle parent = upper.Bounds;
        MoveWindow(panel, MainPanelMenuButton.Ocr, new Point(850, 300));
        Check(upper.Bounds == parent && middle.Location == new Point(850, 300) && bottom.Location == new Point(850, 332),
            "Dragging a middle button detaches it with its descendants and leaves the parent fixed");
        var group = new[] { middle, bottom };
        for (int cancel = 0; cancel < 5; cancel++)
        {
            var origins = group.Select(window => window.Bounds).ToArray();
            commits = actions.Commits;
            MoveWindow(panel, MainPanelMenuButton.Ocr, new Point(500, 380), false);
            if (cancel == 0) Grip(panel, MainPanelMenuButton.Ocr).Capture = false;
            else if (cancel == 1) Call(Grip(panel, MainPanelMenuButton.Ocr), "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, 0, 0, 0));
            else if (cancel == 2) panel.Hide();
            else if (cancel == 3) actions.ToggleLayoutLock();
            else Call(panel, "CancelMenuDrag");
            Check(group.Select(window => window.Bounds).SequenceEqual(origins) && actions.Commits == commits,
                "Cancellation rolls back the whole chain: " + cancel);
            if (cancel == 2) panel.Show();
            if (cancel == 3) actions.ToggleLayoutLock();
        }
        var rollback = group.ToDictionary(window => window, window => window.Bounds);
        MoveWindow(panel, MainPanelMenuButton.Ocr, new Point(500, 380), false);
        var geometry = panel.GetMenuButtonGeometry();
        Call(panel, "FinishMenuDrag", false);
        actions.FailSave = true;
        bool failed = false;
        try { Call(panel, "SaveMenuPositions", rollback, geometry); }
        catch (IOException) { failed = true; }
        actions.FailSave = false;
        Check(failed && rollback.All(pair => pair.Key.Bounds == pair.Value), "Save failure rolls back every member and propagates");
        MoveWindow(panel, MainPanelMenuButton.Ocr, new Point(520, 400));
        Check(middle.Location == new Point(520, 400) && bottom.Top == middle.Bottom, "Group drag recovers after save failure");

        upper.Bounds = new Rectangle(700, 200, 170, 40);
        MoveWindow(panel, MainPanelMenuButton.Ocr, new Point(upper.Left + 6, upper.Bottom + 8));
        Check(middle.Bounds == new Rectangle(700, 240, 170, 40) && bottom.Top == middle.Bottom
            && bottom.Size == new Size(150, 32), "Group snap excludes descendants and preserves the chain after root size inheritance");
        Rectangle area = Screen.FromControl(middle).WorkingArea;
        MoveWindow(panel, MainPanelMenuButton.Ocr, new Point(area.Right - middle.Width + 20, area.Bottom - middle.Height));
        Check(area.Contains(middle.Bounds) && area.Contains(bottom.Bounds) && bottom.Top == middle.Bottom,
            "Working-area clamping moves the whole chain together");
        // Restore a free lower button for the independent drag lifecycle checks.
        MoveWindow(panel, MainPanelMenuButton.Settings, new Point(200, 600));
        MoveWindow(panel, MainPanelMenuButton.Ocr, new Point(300, 500));
    }

    private static void DragLifecycle(MainPanelControlForm panel, ActionBoundary actions)
    {
        var window = Window(panel, MainPanelMenuButton.Ocr);
        for (int cancel = 0; cancel < 5; cancel++)
        {
            Rectangle original = window.Bounds;
            int commits = actions.Commits;
            MoveWindow(panel, MainPanelMenuButton.Ocr, new Point(650, 162), false);
            if (cancel == 0) Grip(panel, MainPanelMenuButton.Ocr).Capture = false;
            else if (cancel == 1) Call(Grip(panel, MainPanelMenuButton.Ocr), "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, 0, 0, 0));
            else if (cancel == 2) panel.Hide();
            else if (cancel == 3) actions.ToggleLayoutLock();
            else Call(panel, "CancelMenuDrag"); // same path as native Escape timer
            Check(window.Bounds == original && Field<object>(panel, "_dragEntry") == null
                && actions.Commits == commits, "Cancellation restores position and size without saving: " + cancel);
            if (cancel == 2) panel.Show();
            if (cancel == 3) actions.ToggleLayoutLock();
        }
        var origin = window.Bounds;
        window.Bounds = new Rectangle(300, 550, 77, 33);
        var geometry = panel.GetMenuButtonGeometry();
        actions.FailSave = true;
        bool failed = false;
        try { Call(panel, "SaveMenuPosition", window, origin, geometry); }
        catch (IOException) { failed = true; }
        actions.FailSave = false;
        Check(failed && window.Bounds == origin, "Save failure propagates and rolls back position and size");
        int count = actions.Commits;
        MoveWindow(panel, MainPanelMenuButton.Ocr, new Point(250, 450));
        Check(actions.Commits == count + 1, "New drag succeeds after cancellation/save failure");
    }

    private static void Resize(MainPanelControlForm panel, ActionBoundary actions)
    {
        var window = Window(panel, MainPanelMenuButton.Ocr);
        Call(window, "OnResizeBegin", EventArgs.Empty);
        window.Size = new Size(1, 1);
        Check(window.Size == new Size(50, 24), "Button can shrink to half width and 20 percent smaller content height");
        Call(window, "OnResizeEnd", EventArgs.Empty);
        var saved = actions.Settings.DetachedButtons.Single(item => item.Button == MainPanelMenuButton.Ocr);
        Check(saved.Width == 50 && saved.Height == 24, "Resizing persists dimensions");
        panel.Size = new Size(1, 1);
        Check(panel.Size == new Size(50, 44), "Header reaches reduced width and height limits");
        panel.Size = new Size(180, 54);
    }

    private static void Restore(MainPanelControlForm panel, ActionBoundary actions)
    {
        var geometry = panel.GetMenuButtonGeometry();
        var item = geometry.Single(value => value.Button == MainPanelMenuButton.Ocr);
        item.X = 850; item.Y = 120; item.Width = 51; item.Height = 24;
        using (var restored = new MainPanelControlForm(actions))
        {
            restored.ApplyViewState(new MainPanelViewState { IsLayoutLocked = true, DetachedButtons = geometry });
            restored.Show();
            Application.DoEvents();
            Check(Window(restored, MainPanelMenuButton.Ocr).Bounds == new Rectangle(850, 120, 51, 24), "Saved geometry applies before first show without default overwrite");
        }
        var bounds = (Rectangle)Call(panel, "ConstrainRestoredMenuBounds", new Point(int.MinValue, int.MaxValue), new Size(int.MaxValue, int.MaxValue));
        Check(Screen.FromRectangle(bounds).WorkingArea.Contains(bounds) && bounds.Width >= 50 && bounds.Height >= 24,
            "Corrupt offscreen/oversized geometry restores inside working area");
    }

    private static ToolStripMenuItem ClickOptions(ContextMenuStrip context)
    {
        return context.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "버튼 설정")
            .DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == "좌클릭");
    }

    private static void PerButtonContext(MainPanelControlForm panel, ActionBoundary actions)
    {
        var context = Field<ContextMenuStrip>(panel, "_menuContext");
        foreach (var id in new[] { MainPanelMenuButton.Ocr, MainPanelMenuButton.AutoSelect, MainPanelMenuButton.Red,
            MainPanelMenuButton.Green, MainPanelMenuButton.Blue, MainPanelMenuButton.Stt, MainPanelMenuButton.Settings,
            MainPanelMenuButton.ManualPrompt1, MainPanelMenuButton.ManualPrompt4, MainPanelMenuButton.ManualPrompt10 })
        {
            var prior = MainPanelSettings.NormalizeMenuButtonOrder(null)
                .ToDictionary(button => button, button => actions.Settings.GetButtonAppearance(button).LeftClickThrough);
            context.Show(Host(panel, id), new Point(5, 5));
            ClickOptions(context).DropDownItems[0].PerformClick(); context.Close();
            Check(actions.Settings.GetButtonAppearance(id).LeftClickThrough, "Clicked button gets its own opt-in: " + id);
            Check(prior.Where(pair => pair.Key != id).All(pair => actions.Settings.GetButtonAppearance(pair.Key).LeftClickThrough == pair.Value),
                "Other button choices remain independent: " + id);
            context.Show(Host(panel, id), new Point(5, 5));
            Check(((ToolStripMenuItem)ClickOptions(context).DropDownItems[0]).Checked, "Reopened menu checks the clicked button only: " + id);
            ClickOptions(context).DropDownItems[1].PerformClick(); context.Close();
            Check(!actions.Settings.GetButtonAppearance(id).LeftClickThrough, "Blocking is local to the clicked button: " + id);
        }
    }

    private static void ContextMenus(MainPanelControlForm panel, ActionBoundary actions)
    {
        var context = Field<ContextMenuStrip>(panel, "_menuContext");
        context.Show(Host(panel, MainPanelMenuButton.Ocr), new Point(5, 5));
        var clickMenu = ClickOptions(context);
        Check(((ToolStripMenuItem)clickMenu.DropDownItems[1]).Checked, "Missing OCR option defaults to block");
        clickMenu.DropDownItems[0].PerformClick(); context.Close();
        context.Show(Host(panel, MainPanelMenuButton.Ocr), new Point(5, 5));
        clickMenu = ClickOptions(context);
        Check(actions.Settings.GetButtonAppearance(MainPanelMenuButton.Ocr).LeftClickThrough
            && ((ToolStripMenuItem)clickMenu.DropDownItems[0]).Checked, "Context selection opts in only OCR and updates its check");
        clickMenu.DropDownItems[1].PerformClick(); context.Close();
        Check(!actions.Settings.GetButtonAppearance(MainPanelMenuButton.Ocr).LeftClickThrough, "Block selection resets only OCR");
        context.Show(panel, new Point(5, 5));
        Check(!context.Items.OfType<ToolStripMenuItem>().Any(item => item.Text == "버튼 설정"), "Header context has no action-button settings");
        context.Close();
        context.Show(Field<Label>(panel, "_lblStatus"), new Point(5, 5));
        Check(!context.Items.OfType<ToolStripMenuItem>().Any(item => item.Text == "버튼 설정"), "Status context has no action-button settings");
        context.Close();
        Call(panel, "BuildMenuContext");
        var remove = (ToolStripMenuItem)context.Items[1];
        Check(!remove.DropDownItems.Cast<ToolStripItem>().Any(item => item.Text == "Setting"), "Settings remains accessible");
        var old = Window(panel, MainPanelMenuButton.Ocr);
        remove.DropDownItems.Cast<ToolStripMenuItem>().Single(item => item.Text == "OCR").PerformClick();
        Check(old.IsDisposed && !actions.Settings.IsMenuButtonVisible(MainPanelMenuButton.Ocr), "Context removal disposes button window");
        Call(panel, "BuildMenuContext");
        ((ToolStripMenuItem)context.Items[0]).DropDownItems.Cast<ToolStripMenuItem>().Single(item => item.Text == "OCR").PerformClick();
        Check(Window(panel, MainPanelMenuButton.Ocr).Visible, "Context addition restores independent button");
        context.Show(panel, new Point(10, 10));
        var submenu = (ToolStripMenuItem)context.Items[1];
        submenu.ShowDropDown();
        var contextInput = Field<TransientMenuInput>(panel, "_contextOutsideInput");
        Check(submenu.DropDown.Visible && contextInput != null, "Visible context menu monitors outside input");
        SimulateMouse(contextInput, 0x0201, new Point(submenu.DropDown.Left + 2, submenu.DropDown.Top + 2));
        Check(context.Visible && submenu.DropDown.Visible, "Input inside submenu keeps context open");
        SimulateMouse(contextInput, 0x020A, new Point(-100, -100));
        Check(!context.Visible && !submenu.DropDown.Visible && Field<IntPtr>(contextInput, "_mouseHook") == IntPtr.Zero,
            "Outside wheel closes entire context menu and releases the hook");
        context.Show(panel, new Point(10, 10));
        Check(context.Visible && !ReferenceEquals(contextInput, Field<TransientMenuInput>(panel, "_contextOutsideInput")),
            "Context menu can reopen with a fresh monitor");
        panel.Hide();
        Check(!context.Visible && Field<TransientMenuInput>(panel, "_contextOutsideInput") == null, "Hiding panel closes context menu");
        actions.Settings.SetMenuButtonVisible(MainPanelMenuButton.Blue, false);
        actions.Apply();
        panel.Show();
        Application.DoEvents();
        Check(!panel.GetDetachedMenuForms().Contains(Window(panel, MainPanelMenuButton.Blue)), "Visibility edits made while hidden apply on next show");
        actions.Settings.SetMenuButtonVisible(MainPanelMenuButton.Blue, true);
        actions.Apply();
    }

    private static void ContextPlacement(MainPanelControlForm panel, ActionBoundary actions)
    {
        var upper = Window(panel, MainPanelMenuButton.Stt);
        var middle = Window(panel, MainPanelMenuButton.Ocr);
        var bottom = Window(panel, MainPanelMenuButton.Settings);
        actions.SetMenuButtonVisible(MainPanelMenuButton.Blue, false);
        upper.Bounds = new Rectangle(500, 200, 140, 30);
        middle.Bounds = new Rectangle(500, 230, 140, 30);
        bottom.Bounds = new Rectangle(500, 260, 140, 30);
        var context = Field<ContextMenuStrip>(panel, "_menuContext");
        bool locked = actions.Settings.LayoutLocked;
        actions.Settings.LayoutLocked = true;
        actions.Settings.DetachedButtons = panel.GetMenuButtonGeometry();
        actions.Apply();
        context.Show(Host(panel, MainPanelMenuButton.Stt), new Point(10, 10));
        ((ToolStripMenuItem)context.Items[0]).DropDownItems.Cast<ToolStripMenuItem>().Single(item => item.Text == "Blue").PerformClick();
        context.Close();
        var created = Window(panel, MainPanelMenuButton.Blue);
        Check(created.Bounds == new Rectangle(bottom.Left, bottom.Bottom, bottom.Width, bottom.Height),
            "Context addition appears below the clicked magnetic group even while locked");
        var saved = actions.Settings.DetachedButtons.Single(item => item.Button == MainPanelMenuButton.Blue);
        Check(saved.X == created.Left && saved.Y == created.Top, "Context placement is retained in saved geometry");
        actions.Settings.LayoutLocked = locked;
        actions.Apply();
    }

    private static void PromptContextMenus(MainPanelControlForm panel, ActionBoundary actions)
    {
        var context = Field<ContextMenuStrip>(panel, "_menuContext");
        var first = new PromptItem { Title = "same title" };
        var second = new PromptItem { Title = "same title" };
        var empty = new MainPanelPromptSelectionItem("none", "none", null);
        var items = new[] { empty, new MainPanelPromptSelectionItem(first.Id.ToString(), first.Title, first),
            new MainPanelPromptSelectionItem(second.Id.ToString(), second.Title, second) };
        var selected = Enumerable.Repeat(first.Id.ToString(), 10).ToArray();
        selected[3] = second.Id.ToString();
        panel.SetPromptItems(items, selected);
        var selectors = Field<List<PromptDropDownButton>>(panel, "_promptSelectors");
        foreach (int slot in new[] { 0, 3, 9, 0 })
        {
            context.Show(selectors[slot], new Point(5, 5));
            var edit = context.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "프롬프트 편집");
            Check(edit.Enabled, "A selected manual prompt offers editing");
            edit.PerformClick();
            context.Close();
            Check(actions.EditedPrompts.Last() == (slot == 3 ? second.Id : first.Id),
                "Right-click source routes the correct selected ID across noncontiguous manual slots");
        }
        foreach (int slot in new[] { 0, 3, 9, 0 })
        {
            var before = panel.GetSelectedPromptIds().ToArray();
            context.Show(selectors[slot], new Point(5, 5));
            var select = context.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "프롬프트 선택");
            Check(select.Enabled, "Manual prompt context offers selection");
            select.PerformClick();
            Application.DoEvents();
            var popup = Field<PromptDropDownPopupForm>(selectors[slot], "_popupForm");
            Check(!context.Visible && Field<TransientMenuInput>(panel, "_contextOutsideInput") == null
                && popup != null && popup.Visible, "Context closes before opening the existing prompt picker");
            string selectedId = (slot == 3 ? first.Id : second.Id).ToString();
            popup.Controls.OfType<FixedBorderButton>().ElementAt(slot == 3 ? 1 : 2).PerformClick();
            Check(popup.IsDisposed && selectors[slot].SelectedId == selectedId
                && actions.Selections.Last().Key == slot && actions.Selections.Last().Value == selectedId,
                "Picker selection routes the correct ID and slot even with duplicate titles");
            Check(panel.GetSelectedPromptIds().Where((id, index) => index != slot)
                .SequenceEqual(before.Where((id, index) => index != slot)), "Selection preserves all other prompt slots");
        }
        selectors[0].SetItems(null, null);
        context.Show(selectors[0], new Point(5, 5));
        var noCandidates = context.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "프롬프트 선택");
        Check(!noCandidates.Enabled, "Empty candidate list disables prompt selection");
        context.Close();
        selectors[0].ShowPromptSelection();
        Check(Field<PromptDropDownPopupForm>(selectors[0], "_popupForm") == null, "Empty list cannot open a picker");
        selectors[0].SetItems(items, "none");
        context.Show(selectors[0], new Point(5, 5));
        Check(context.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "프롬프트 선택").Enabled,
            "An unassigned slot can still select a prompt");
        context.Close();
        selectors[0].Enabled = false;
        context.Show(Host(panel, MainPanelMenuButton.ManualPrompt1), new Point(5, 5));
        Check(!context.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "프롬프트 선택").Enabled,
            "Busy prompt selection stays disabled through the host context");
        context.Close();
        selectors[0].ShowPromptSelection();
        Check(Field<PromptDropDownPopupForm>(selectors[0], "_popupForm") == null, "Disabled selector cannot open a picker");
        selectors[0].Enabled = true;
        selectors[0].SetItems(items, second.Id.ToString());
        context.Show(selectors[0], new Point(5, 5));
        context.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "프롬프트 편집").PerformClick();
        context.Close();
        Check(actions.EditedPrompts.Last() == second.Id, "Reopened context uses the updated prompt selection");
        selectors[0].SetItems(items, "none");
        context.Show(selectors[0], new Point(5, 5));
        var unavailable = context.Items.OfType<ToolStripMenuItem>().Single(item => item.Text == "프롬프트 편집");
        int edited = actions.EditedPrompts.Count;
        unavailable.PerformClick();
        context.Close();
        Check(!unavailable.Enabled && actions.EditedPrompts.Count == edited, "Empty slot cannot send an edit request");
        foreach (Control source in new[] { (Control)panel, Host(panel, MainPanelMenuButton.AutoSelect),
            Host(panel, MainPanelMenuButton.Ocr), Host(panel, MainPanelMenuButton.Stt), Host(panel, MainPanelMenuButton.Settings) })
        {
            context.Show(source, new Point(5, 5));
            Check(!context.Items.OfType<ToolStripMenuItem>().Any(item => item.Text == "프롬프트 편집"),
                "A source without a specific prompt does not offer prompt editing");
            Check(!context.Items.OfType<ToolStripMenuItem>().Any(item => item.Text == "프롬프트 선택"),
                "A source without a manual prompt slot does not offer prompt selection");
            context.Close();
        }
    }

    private static void Prompts(MainPanelControlForm panel, ActionBoundary actions, string output)
    {
        for (int i = 1; i < 10; i++) actions.Settings.SetMenuButtonVisible(MainPanelSettings.GetManualPromptButton(i), true);
        actions.Apply();
        Check(panel.GetDetachedMenuForms().Count() == 17, "All ten prompt slots have independent windows");
        var items = Enumerable.Range(0, 10).Select(i => new MainPanelPromptSelectionItem("id" + i,
            i == 0 ? "Long prompt caption extending beyond a narrow button" : i == 1 ? "P" : "Prompt " + i,
            new PromptItem { Hotkey = i == 0 ? Keys.K : Keys.None, HotkeyModifiers = GlobalHotkey.MOD_CONTROL })).ToList();
        panel.SetPromptItems(items, items.Select(item => item.Id));
        Check(panel.GetSelectedPromptIds().SequenceEqual(items.Select(item => item.Id)), "All selectors preserve distinct selected IDs");
        var selectors = Field<List<PromptDropDownButton>>(panel, "_promptSelectors");
        var first = Window(panel, MainPanelMenuButton.ManualPrompt1);
        first.Bounds = new Rectangle(600, 320, 68, 30);
        Pump(30);
        Check(panel.GetMenuForms().Count() == 17, "Long titles remain inside buttons without extra caption windows");
        Check(Field<ToolTip>(selectors[0], "_captionToolTip").GetToolTip(selectors[0]) == "Ctrl + K", "Prompt shortcut stays available with end ellipsis");
        selectors[0].SetItems(items, "id1");
        Check(Field<ToolTip>(selectors[0], "_captionToolTip").GetToolTip(selectors[0]) == "단축키 없음", "Prompt tooltip follows selected shortcut");
        selectors[0].SetItems(items.Concat(new[] { new MainPanelPromptSelectionItem("none", "none", null) }), "none");
        Check(Field<ToolTip>(selectors[0], "_captionToolTip").GetToolTip(selectors[0]) == string.Empty, "Empty prompt slot clears its hint");
        selectors[0].SetItems(items, "id0");
        PromptDismissal(selectors[0]);
        PerButtonContext(panel, actions);
        NativeShortcutHints(panel, actions, selectors[0]);
        Alignment(panel, actions, selectors[0]);
        selectors[9].SetItems(items, "id0");
        actions.Settings.SetMenuButtonVisible(MainPanelMenuButton.ManualPrompt10, false); actions.Apply();
        actions.Settings.SetMenuButtonVisible(MainPanelMenuButton.ManualPrompt10, true); actions.Apply();
        Check(selectors[9].Visible && Field<ToolTip>(selectors[9], "_captionToolTip").GetToolTip(selectors[9]) == "Ctrl + K",
            "Readding a prompt gives its new native host the current shortcut hint");
        int executions = actions.Executions;
        Call(selectors[9], "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, selectors[9].Width - 2, selectors[9].Height / 2, 0));
        Call(selectors[9], "OnClick", EventArgs.Empty);
        Check(actions.Executions == executions + 1 && Field<PromptDropDownPopupForm>(selectors[9], "_popupForm") == null,
            "The full prompt button still executes exactly once");
    }

    private static void Alignment(MainPanelControlForm panel, ActionBoundary actions, PromptDropDownButton selector)
    {
        bool originalLock = actions.Settings.LayoutLocked;
        var buttons = new[] { Field<FixedBorderButton>(panel, "_btnAuto"), Field<FixedBorderButton>(panel, "_btnOcrRed"),
            Field<FixedBorderButton>(panel, "_btnOcrGreen"), Field<FixedBorderButton>(panel, "_btnOcrBlue"),
            Field<FixedBorderButton>(panel, "_btnOcr"), Field<FixedBorderButton>(panel, "_btnRecord"), selector };
        foreach (var button in buttons) button.FindForm().Width = 200;
        foreach (var button in buttons)
        {
            Call(button, "OnMouseLeave", EventArgs.Empty);
            using (var before = new Bitmap(24, button.Height))
            using (var after = new Bitmap(24, button.Height))
            {
                using (var full = new Bitmap(button.Width, button.Height))
                { button.DrawToBitmap(full, button.ClientRectangle); using (var g = Graphics.FromImage(before)) g.DrawImageUnscaled(full, 0, 0); }
                actions.Settings.LayoutLocked = !actions.Settings.LayoutLocked; actions.Apply();
                using (var full = new Bitmap(button.Width, button.Height))
                { button.DrawToBitmap(full, button.ClientRectangle); using (var g = Graphics.FromImage(after)) g.DrawImageUnscaled(full, 0, 0); }
                Check(Enumerable.Range(0, 24).All(x => Enumerable.Range(0, before.Height)
                    .All(y => before.GetPixel(x, y).ToArgb() == after.GetPixel(x, y).ToArgb())), "Dock changes retain the exact left text pixels: " + button.Text);
                Check(Enumerable.Range(0, 4).Any(x => Enumerable.Range(0, before.Height)
                    .Any(y => before.GetPixel(x, y).ToArgb() != button.BackColor.ToArgb())), "Caption begins at the left edge: " + button.Text);
            }
        }
        actions.Settings.LayoutLocked = originalLock;
        actions.Apply();
    }

    private static void HoverBorders(MainPanelControlForm panel, string output)
    {
        foreach (string field in new[] { "_btnMove", "_btnPinnedToggle", "_btnDockToggle", "_btnClose" })
        {
            var icon = Field<FixedBorderButton>(panel, field);
            Call(icon, "OnMouseEnter", EventArgs.Empty);
            Check(!icon.ShowHoverBorder, "Header control has no hover outline: " + field);
            using (var image = new Bitmap(icon.Width, icon.Height))
            {
                icon.DrawToBitmap(image, icon.ClientRectangle);
                Check(image.GetPixel(0, 0).ToArgb() == icon.BackColor.ToArgb(), "Header corner stays borderless: " + field);
            }
        }
        using (var image = new Bitmap(panel.Width, panel.Height))
        {
            panel.DrawToBitmap(image, panel.ClientRectangle);
            Check(image.GetPixel(0, 0).ToArgb() == Field<Button>(panel, "_btnDockToggle").BackColor.ToArgb()
                || image.GetPixel(0, 0).ToArgb() == Field<Button>(panel, "_btnMove").BackColor.ToArgb(), "Header has no enclosing gray border");
            Check(image.GetPixel(0, image.Height - 1).ToArgb() == Color.White.ToArgb(), "Status area has no enclosing border");
        }
        foreach (string field in new[] { "_btnOcrRed", "_btnOcrGreen", "_btnOcrBlue", "_btnOcr", "_btnAuto", "_btnRecord", "_btnSettings" })
            Check(Field<FixedBorderButton>(panel, field).ShowHoverBorder, "Main-panel button enables hover border: " + field);
        Check(Field<List<PromptDropDownButton>>(panel, "_promptSelectors").All(button => button.ShowHoverBorder),
            "All manual prompt slots enable hover borders");
        Check(Field<IDictionary>(panel, "_menuEntries").Values.Cast<object>()
            .All(entry => !((FixedBorderButton)Field<Button>(entry, "Grip")).ShowHoverBorder), "Move grips have no action hover border");
        using (var button = new FixedBorderButton { Size = new Size(120, 28), BackColor = Color.FromArgb(71, 140, 93), ShowHoverBorder = true })
        using (var image = new Bitmap(button.Width, button.Height))
        {
            button.DrawToBitmap(image, button.ClientRectangle);
            Check(image.GetPixel(0, 0).ToArgb() == button.BackColor.ToArgb(), "Idle button stays borderless");
            Call(button, "OnMouseEnter", EventArgs.Empty);
            button.DrawToBitmap(image, button.ClientRectangle);
            Color expected = Color.FromArgb(6, 13, 8);
            Check(Enumerable.Range(0, button.Width).All(x => image.GetPixel(x, 0).ToArgb() == expected.ToArgb()
                && image.GetPixel(x, button.Height - 1).ToArgb() == expected.ToArgb())
                && Enumerable.Range(0, button.Height).All(y => image.GetPixel(0, y).ToArgb() == expected.ToArgb()
                && image.GetPixel(button.Width - 1, y).ToArgb() == expected.ToArgb()), "Green example draws four continuous solid edges in #060D08");
            Check(image.GetPixel(1, 1).ToArgb() == button.BackColor.ToArgb() && button.Size == new Size(120, 28),
                "Hover border is one pixel inside the unchanged bounds");
            image.Save(Path.Combine(output, "button-hover-green-preview.png"));
            for (int gray = 0; gray <= 255; gray++)
            {
                button.BackColor = Color.FromArgb(gray, gray, gray);
                button.DrawToBitmap(image, button.ClientRectangle);
                Color edge = image.GetPixel(0, 0);
                Check(edge.R == edge.G && edge.G == edge.B && Math.Abs(edge.R - gray) >= 127,
                    "Gray hover value differs by at least 50 percentage points within rounding: " + gray);
            }
            foreach (string state in new[] { "leave", "disabled", "hidden" })
            {
                Call(button, "OnMouseEnter", EventArgs.Empty);
                if (state == "leave") Call(button, "OnMouseLeave", EventArgs.Empty);
                else if (state == "disabled") { button.Enabled = false; button.Enabled = true; }
                else { button.Hide(); button.Show(); }
                button.DrawToBitmap(image, button.ClientRectangle);
                Check(image.GetPixel(0, 0).ToArgb() == button.BackColor.ToArgb(), "Hover border clears after " + state);
            }
        }
    }

    private static void TransparentHover(Form window, FixedBorderButton button, Form backdrop, string output)
    {
        var surface = Field<MainPanelTransparentButtonSurface>(window, "_transparentSurface");
        var timer = Field<System.Windows.Forms.Timer>(surface, "_hoverRefreshTimer");
        IntPtr foreground = WindowManager.GetForegroundWindow(), focus = WindowManager.GetFocusedControlHandle();
        Check(GetWindowDisplayAffinity(window.Handle, out uint affinity), "Read initial display affinity");
        Color originalBackground = backdrop.BackColor;
        using (var stripe = new Panel { Bounds = new Rectangle(160, 0, 300, backdrop.Height), BackColor = Color.Gold })
        {
            backdrop.Controls.Add(stripe);
            foreach (Color background in new[] { Color.CornflowerBlue, Color.Black, Color.White })
            {
                backdrop.BackColor = background;
                stripe.BackColor = background == Color.Black ? Color.Lime : Color.Gold;
                Call(button, "OnMouseEnter", EventArgs.Empty);
                for (int repeat = 0; repeat < 3; repeat++)
                {
                    Pump(180);
                    Point origin = button.PointToScreen(Point.Empty);
                    using (var image = new Bitmap(button.Width, button.Height))
                    {
                        using (Graphics graphics = Graphics.FromImage(image)) graphics.CopyFromScreen(origin, Point.Empty, image.Size);
                        Func<int, int, bool> matches = (x, y) =>
                        {
                            Color below = origin.X + x >= backdrop.Left + stripe.Left ? stripe.BackColor : backdrop.BackColor;
                            Color actual = image.GetPixel(x, y);
                            return Math.Abs(actual.R - (255 - below.R)) <= 2 && Math.Abs(actual.G - (255 - below.G)) <= 2
                                && Math.Abs(actual.B - (255 - below.B)) <= 2;
                        };
                        Check(Enumerable.Range(0, image.Width).All(x => matches(x, 0) && matches(x, image.Height - 1))
                            && Enumerable.Range(0, image.Height).All(y => matches(0, y) && matches(image.Width - 1, y)),
                            "Transparent border inverts every underlying pixel without self-feedback: " + background + " repeat " + repeat);
                        if (background == Color.CornflowerBlue && repeat == 0)
                            image.Save(Path.Combine(output, "button-hover-transparent-preview.png"));
                    }
                    Check(GetWindowDisplayAffinity(window.Handle, out uint restored) && restored == affinity,
                        "Transparent border restores capture affinity after sampling");
                    Check(WindowFromPoint(button.PointToScreen(new Point(button.Width - 10, button.Height / 2))) == button.Handle,
                        "Hover retains full native input area");
                    window.Left += 3;
                    Call(button, "OnMouseEnter", EventArgs.Empty);
                }
            }
            Check(timer.Enabled, "Only hovered transparent buttons refresh their background");
            Call(button, "OnMouseLeave", EventArgs.Empty); Pump(140);
            Check(!timer.Enabled, "Leaving a transparent button stops background sampling");
            using (var image = new Bitmap(1, 1))
            {
                using (Graphics graphics = Graphics.FromImage(image)) graphics.CopyFromScreen(button.PointToScreen(Point.Empty), Point.Empty, image.Size);
                Check(image.GetPixel(0, 0).R >= 250 && image.GetPixel(0, 0).G >= 250 && image.GetPixel(0, 0).B >= 250,
                    "Leaving restores the original transparent corner");
            }
            Call(button, "OnMouseEnter", EventArgs.Empty); Pump(140);
            button.Enabled = false; Pump(140);
            Check(!timer.Enabled, "Disabling a transparent button stops sampling");
            button.Enabled = true;
            Call(button, "OnMouseEnter", EventArgs.Empty); Pump(140);
            window.Hide(); Pump(140);
            Check(!timer.Enabled, "Hiding a transparent button stops sampling");
            Check(!button.IsHoverBorderVisible, "Hiding clears transparent hover state");
            window.Show(); Pump(140);
            Check(!timer.Enabled || button.RectangleToScreen(button.ClientRectangle).Contains(Cursor.Position),
                "Showing the window only resumes sampling after an actual mouse enter");
        }
        backdrop.BackColor = originalBackground;
        Pump(80);
        Check(WindowManager.GetForegroundWindow() == foreground && WindowManager.GetFocusedControlHandle() == focus,
            "Sampling and movement preserve foreground and focused window");
    }

    private static void TransparentHoverExclusionFailure(Form backdrop)
    {
        int attempts = 0;
        bool reject = true;
        bool failRestore = false;
        Exception failure = null;
        using (var window = new Backdrop { Layered = true, FormBorderStyle = FormBorderStyle.None,
            StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(180, 190, 160, 32), TopMost = true })
        using (var button = new FixedBorderButton { Bounds = new Rectangle(6, 2, 140, 28),
            BackColor = Color.FromArgb(71, 140, 93), ShowHoverBorder = true })
        using (var surface = new MainPanelTransparentButtonSurface(window, ex => failure = ex, (handle, affinity) =>
        {
            if (affinity == 0x11)
            {
                attempts++;
                if (reject) return false;
            }
            // Restore the real window even when simulating a failed restore.
            return SetWindowDisplayAffinity(handle, affinity) && !(failRestore && affinity == 0);
        }))
        using (var image = new Bitmap(button.Width, button.Height))
        {
            window.Controls.Add(button);
            surface.Enabled = true;
            window.Show(backdrop);
            Pump(80);
            var timer = Field<System.Windows.Forms.Timer>(surface, "_hoverRefreshTimer");
            Point origin = button.PointToScreen(Point.Empty);
            Action capture = () =>
            {
                using (Graphics graphics = Graphics.FromImage(image))
                    graphics.CopyFromScreen(origin, Point.Empty, image.Size);
            };
            Call(button, "OnMouseEnter", EventArgs.Empty);
            Pump(150);
            button.Invalidate();
            Pump(150);
            capture();
            Check(failure == null && attempts == 1 && !timer.Enabled,
                "Rejected exclusion does not report a fatal error or retry during hover");
            Color solid = Color.FromArgb(6, 13, 8);
            Check(image.GetPixel(0, 0).ToArgb() == solid.ToArgb()
                && image.GetPixel(image.Width - 1, image.Height - 1).ToArgb() == solid.ToArgb(),
                "Rejected exclusion draws the ordinary button border at the child offset");
            Color interior = image.GetPixel(1, 1);
            Check(Math.Abs(interior.B - backdrop.BackColor.B) <= 2
                && WindowFromPoint(button.PointToScreen(new Point(15, 12))) == button.Handle,
                "Fallback leaves the interior transparent and interactive");
            Call(button, "OnMouseLeave", EventArgs.Empty);
            Pump(120);
            capture();
            Check(image.GetPixel(0, 0).ToArgb() == interior.ToArgb(), "Leave clears the fallback border");
            reject = false;
            Call(button, "OnMouseEnter", EventArgs.Empty);
            Pump(180);
            capture();
            Check(failure == null && attempts > 1 && timer.Enabled
                && Math.Abs(image.GetPixel(0, 0).B - (255 - backdrop.BackColor.B)) <= 2,
                "New hover resumes live inversion when exclusion succeeds");
            failRestore = true;
            button.Invalidate();
            Pump(150);
            Check(failure is System.ComponentModel.Win32Exception && failure.Message.Contains("복원")
                && !timer.Enabled, "A failed affinity restore still reports an error and stops sampling");
        }
    }

    private static void Appearance(MainPanelControlForm panel, ActionBoundary actions, string output)
    {
        var context = Field<ContextMenuStrip>(panel, "_menuContext");
        var window = Window(panel, MainPanelMenuButton.Ocr);
        var button = Field<FixedBorderButton>(panel, "_btnOcr");
        Func<string, ToolStripMenuItem> option = name => context.Items.OfType<ToolStripMenuItem>()
            .Single(item => item.Text == "버튼 설정").DropDownItems.OfType<ToolStripMenuItem>().Single(item => item.Text == name);
        context.Show(button, new Point(5, 5));
        Check(option("배경색").DropDownItems.Count == 2 && option("배경색").DropDownItems[0].Text == "투명"
            && option("배경색").DropDownItems[1].Text.Contains("스포이트"), "Background menu names transparency and screen eyedropper correctly");
        option("배경색").DropDownItems[0].PerformClick();
        context.Close();
        Pump(80);
        Check(actions.Settings.GetButtonAppearance(MainPanelMenuButton.Ocr).TransparentBackground
            && (GetWindowLong(window.Handle, -20) & 0x80000) != 0, "Transparency is stored only on the clicked button and enables per-pixel rendering");
        Check(!actions.Settings.GetButtonAppearance(MainPanelMenuButton.Stt).TransparentBackground, "Other buttons keep their appearance");
        foreach (string label in new[] { "빨강", "파랑", "초록", "검정", "회색", "흰색" })
        {
            context.Show(button, new Point(5, 5));
            option("글자색").DropDownItems.Cast<ToolStripMenuItem>().Single(item => item.Text == label).PerformClick();
            context.Close();
            Pump(40);
            Check(button.ForeColor == (label == "검정" ? Color.Black : label == "회색" ? Color.Gray : label == "빨강" ? Color.Red
                : label == "파랑" ? Color.Blue : label == "초록" ? Color.Green : Color.White),
                "Text color updates the clicked button: " + label);
        }

        Form owner = window.Owner;
        Rectangle originalBounds = window.Bounds;
        using (var backdrop = new Backdrop { FormBorderStyle = FormBorderStyle.None, ShowInTaskbar = false,
            StartPosition = FormStartPosition.Manual, Bounds = new Rectangle(120, 170, 500, 200), BackColor = Color.CornflowerBlue, TopMost = true })
        try
        {
            backdrop.Show();
            window.Owner = backdrop;
            window.Bounds = new Rectangle(180, 240, 180, 30);
            window.TopMost = true;
            window.BringToFront();
            WindowManager.SetTopmost(window.Handle, preserveOwnerZOrder: true);
            Pump(100);
            Point emptyPixel = button.PointToScreen(new Point(button.Width - 10, button.Height / 2));
            Check(WindowFromPoint(emptyPixel) == button.Handle, "Transparent button background still receives native input across its full rectangle");
            using (var capture = new Bitmap(window.Width, window.Height))
            {
                using (Graphics graphics = Graphics.FromImage(capture)) graphics.CopyFromScreen(window.Location, Point.Empty, capture.Size);
                Color background = capture.GetPixel(window.Width - 25, window.Height / 2);
                Check(Math.Abs(background.R - backdrop.BackColor.R) <= 2 && Math.Abs(background.G - backdrop.BackColor.G) <= 2
                    && Math.Abs(background.B - backdrop.BackColor.B) <= 2, "Transparent background reveals the actual external pixels");
                Check(Enumerable.Range(0, capture.Width).Any(x => Enumerable.Range(0, capture.Height)
                    .Any(y => { Color pixel = capture.GetPixel(x, y); return pixel.R > 240 && pixel.G > 240 && pixel.B > 240; })),
                    "White text remains opaque over transparent background");
                capture.Save(Path.Combine(output, "button-transparent-preview.png"));
            }
            int executions = actions.Executions;
            button.PerformClick();
            Check(actions.Executions == executions + 1, "Transparent action still executes exactly once");
            window.Hide(); window.Show(); Pump(50);
            Check(WindowFromPoint(emptyPixel) == button.Handle, "Transparent input survives hide/show");

            TransparentHover(window, button, backdrop, output);
            TransparentHoverExclusionFailure(backdrop);

            context.Show(button, new Point(5, 5));
            option("배경색").DropDownItems[1].PerformClick();
            Pump(50);
            var picker = Field<ScreenColorPickerForm>(panel, "_colorPicker");
            Check(!context.Visible && picker != null && picker.Visible, "Eyedropper replaces the context menu with a screen picker");
            Point sample = picker.PointToClient(new Point(backdrop.Left + 35, backdrop.Top + 110));
            Call(picker, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, sample.X, sample.Y, 0));
            Check(actions.Settings.GetButtonAppearance(MainPanelMenuButton.Ocr).TransparentBackground, "Eyedropper waits for mouse release before committing");
            Call(picker, "OnMouseUp", new MouseEventArgs(MouseButtons.Left, 1, sample.X, sample.Y, 0));
            Pump(80);
            var selected = actions.Settings.GetButtonAppearance(MainPanelMenuButton.Ocr);
            Check(picker.IsDisposed && !selected.TransparentBackground && selected.BackgroundArgb == backdrop.BackColor.ToArgb()
                && button.BackColor.ToArgb() == backdrop.BackColor.ToArgb(), "Screen sample restores an opaque background and persists the exact RGB value");
            Check((GetWindowLong(window.Handle, -20) & 0x80000) == 0 && window.Padding == Padding.Empty,
                "Solid background removes the layered surface and button border");
            using (var capture = new Bitmap(window.Width, window.Height))
            {
                window.DrawToBitmap(capture, new Rectangle(Point.Empty, capture.Size));
                Check(capture.GetPixel(0, 0).ToArgb() == backdrop.BackColor.ToArgb()
                    && capture.GetPixel(capture.Width - 1, capture.Height - 1).ToArgb() == backdrop.BackColor.ToArgb(),
                    "Both outer corners use the selected background without border pixels");
            }
            foreach (bool escape in new[] { false, true })
            {
                context.Show(button, new Point(5, 5));
                option("배경색").DropDownItems[1].PerformClick();
                Pump(40);
                picker = Field<ScreenColorPickerForm>(panel, "_colorPicker");
                if (escape)
                {
                    IntPtr key = Marshal.AllocHGlobal(sizeof(int));
                    try { Marshal.WriteInt32(key, (int)Keys.Escape); Call(Field<TransientMenuInput>(picker, "_input"), "OnKeyboardInput", 0, new IntPtr(0x0100), key); }
                    finally { Marshal.FreeHGlobal(key); }
                }
                else
                {
                    Call(picker, "OnMouseDown", new MouseEventArgs(MouseButtons.Right, 1, sample.X, sample.Y, 0));
                    Call(picker, "OnMouseUp", new MouseEventArgs(MouseButtons.Right, 1, sample.X, sample.Y, 0));
                }
                Pump(60);
                Check(picker.IsDisposed && Field<ScreenColorPickerForm>(panel, "_colorPicker") == null
                    && actions.Settings.GetButtonAppearance(MainPanelMenuButton.Ocr).BackgroundArgb == selected.BackgroundArgb,
                    "Canceled picker preserves the previous color and can reopen: " + escape);
            }
            foreach (string reason in new[] { "capture", "display", "hide" })
            {
                context.Show(button, new Point(5, 5));
                option("배경색").DropDownItems[1].PerformClick();
                Pump(30);
                picker = Field<ScreenColorPickerForm>(panel, "_colorPicker");
                if (reason == "capture")
                {
                    Call(picker, "OnMouseDown", new MouseEventArgs(MouseButtons.Left, 1, sample.X, sample.Y, 0));
                    picker.Capture = false;
                }
                else if (reason == "display") SendMessage(picker.Handle, 0x007E, IntPtr.Zero, IntPtr.Zero);
                else panel.Hide();
                Pump(60);
                Check(picker.IsDisposed && Field<ScreenColorPickerForm>(panel, "_colorPicker") == null
                    && actions.Settings.GetButtonAppearance(MainPanelMenuButton.Ocr).BackgroundArgb == selected.BackgroundArgb,
                    "Interrupted picker releases its resources without changing the color: " + reason);
                if (!panel.Visible) { panel.Show(); Pump(30); }
            }
        }
        finally
        {
            window.Owner = owner;
            window.Bounds = originalBounds;
        }
    }

    private sealed class Backdrop : Form
    {
        public bool Layered { get; set; }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var value = base.CreateParams; value.ExStyle |= 0x08000080 | (Layered ? 0x80000 : 0); return value; }
        }
    }

    private static void Pump(int milliseconds)
    {
        var watch = System.Diagnostics.Stopwatch.StartNew();
        while (watch.ElapsedMilliseconds < milliseconds) { Application.DoEvents(); System.Threading.Thread.Sleep(10); }
    }

    private static void NativeShortcutHints(MainPanelControlForm panel, ActionBoundary actions, PromptDropDownButton selector)
    {
        Point pointer = Cursor.Position;
        IntPtr foreground = WindowManager.GetForegroundWindow(), focus = WindowManager.GetFocusedControlHandle();
        try
        {
            foreach (string name in new[] { "_btnAuto", "_btnOcrRed", "_btnOcrGreen", "_btnOcrBlue" })
            {
                var button = Field<Button>(panel, name);
                var tips = Field<ToolTip>(button.FindForm(), "ShortcutTips");
                string expected = name == "_btnAuto" ? "Ctrl + A" : name == "_btnOcrRed" ? "Ctrl + Shift + W" : "단축키 없음";
                Check(tips.GetToolTip(button) == expected, "Global shortcut payload follows the button: " + name);
                ShowNativeHint(button, tips);
                Call(button.FindForm(), "RecreateHandle"); Pump(30);
                tips = Field<ToolTip>(button.FindForm(), "ShortcutTips");
                Check(tips.GetToolTip(button) == expected, "Handle recreation retains current shortcut: " + name);
                ShowNativeHint(button, tips);
                if (name == "_btnAuto")
                {
                    var appearance = actions.Settings.GetButtonAppearance(MainPanelMenuButton.AutoSelect);
                    appearance.TransparentBackground = true;
                    actions.SetMenuButtonAppearance(appearance);
                    tips = Field<ToolTip>(button.FindForm(), "ShortcutTips");
                    ShowNativeHint(button, tips);
                    appearance.TransparentBackground = false;
                    actions.SetMenuButtonAppearance(appearance);
                }
            }
            Check(Field<ToolTip>(selector, "_captionToolTip").GetToolTip(selector) == "Ctrl + K", "Prompt native tooltip retains the current shortcut");
            var status = Field<Label>(panel, "_lblStatus");
            string message = "A complete status message extending far beyond the narrow status area, including the failure and recovery detail.";
            status.Text = message;
            var statusTips = Field<ToolTip>(panel, "_shortcutTips");
            Check(statusTips.GetToolTip(status) == message, "Status tooltip contains the complete untruncated message");
            ShowNativeHint(status, statusTips);
            status.Text = "Updated status";
            Check(statusTips.GetToolTip(status) == "Updated status", "Status tooltip follows direct status changes");
            Check(WindowManager.GetForegroundWindow() == foreground && WindowManager.GetFocusedControlHandle() == focus,
                "Native shortcut/status hints do not take external focus");
        }
        finally { Cursor.Position = pointer; }
    }

    private static void ShowNativeHint(Control control, ToolTip tip)
    {
        Form host = control.FindForm();
        Point previousLocation = host.Location;
        bool previousTopmost = host.TopMost;
        try
        {
        host.Location = new Point(300, 220);
        host.TopMost = true; host.BringToFront();
        Call(control, "OnMouseHover", EventArgs.Empty);
        Pump(30);
        var native = Field<NativeWindow>(tip, "window");
        Check(native.Handle != IntPtr.Zero && (GetWindowLong(native.Handle, -16) & 1) != 0, "Actual native tooltip enables inactive-window hints");
        Check(IsWindowVisible(native.Handle), "Hover handler presents the actual native tooltip: " + control.Text);
        Check(SendMessage(native.Handle, 0x0415, (IntPtr)3, IntPtr.Zero).ToInt32() == 600, "Native tooltip retains the shortcut hint delay");
        Call(control, "OnMouseLeave", EventArgs.Empty);
        Check(!IsWindowVisible(native.Handle), "Leaving hides the native tooltip: " + control.Text);
        }
        finally
        {
            host.Location = previousLocation;
            host.TopMost = previousTopmost;
        }
    }

    private static void SimulateMouse(TransientMenuInput input, int message, Point point)
    {
        IntPtr data = Marshal.AllocHGlobal(2 * sizeof(int));
        try
        {
            Marshal.WriteInt32(data, point.X);
            Marshal.WriteInt32(data, sizeof(int), point.Y);
            Call(input, "OnMouseInput", 0, new IntPtr(message), data);
            Application.DoEvents();
        }
        finally { Marshal.FreeHGlobal(data); }
    }

    private static void PromptDismissal(PromptDropDownButton selector)
    {
        IntPtr foreground = WindowManager.GetForegroundWindow();
        selector.ShowPromptSelection();
        var popup = Field<PromptDropDownPopupForm>(selector, "_popupForm");
        Check(popup != null && popup.Visible, "Prompt picker opens");
        selector.ShowPromptSelection();
        Check(ReferenceEquals(popup, Field<PromptDropDownPopupForm>(selector, "_popupForm")),
            "Repeated open preserves the same picker");
        var input = Field<TransientMenuInput>(popup, "_outsideInput");
        SimulateMouse(input, 0x0201, new Point(popup.Left + 2, popup.Top + 2));
        Check(popup.Visible, "Input in the picker keeps it open");
        SimulateMouse(input, 0x0201, new Point(-100, -100));
        Check(popup.IsDisposed && Field<PromptDropDownPopupForm>(selector, "_popupForm") == null
            && Field<IntPtr>(input, "_mouseHook") == IntPtr.Zero && Field<IntPtr>(input, "_keyboardHook") == IntPtr.Zero,
            "Outside click dismisses picker and releases both hooks");
        Check(WindowManager.GetForegroundWindow() == foreground, "Picker dismissal keeps foreground focus");

        selector.ShowPromptSelection();
        popup = Field<PromptDropDownPopupForm>(selector, "_popupForm");
        input = Field<TransientMenuInput>(popup, "_outsideInput");
        SimulateMouse(input, 0x0201, selector.PointToScreen(new Point(selector.Width - 1, selector.Height / 2)));
        Check(popup.IsDisposed, "Clicking the prompt button dismisses the picker as outside input");
        selector.ShowPromptSelection();
        popup = Field<PromptDropDownPopupForm>(selector, "_popupForm");
        selector.Enabled = false;
        Check(popup.IsDisposed, "Disabling the selector closes its picker");
        selector.Enabled = true;
        selector.ShowPromptSelection();
        popup = Field<PromptDropDownPopupForm>(selector, "_popupForm");
        Check(popup != null && popup.Visible, "Picker reopens after outside dismissal");
        input = Field<TransientMenuInput>(popup, "_outsideInput");
        IntPtr key = Marshal.AllocHGlobal(sizeof(int));
        try
        {
            Marshal.WriteInt32(key, (int)Keys.Escape);
            Call(input, "OnKeyboardInput", 0, new IntPtr(0x0100), key);
            Application.DoEvents();
            Check(popup.IsDisposed, "Escape dismisses the nonactivating picker");
        }
        finally { Marshal.FreeHGlobal(key); }
    }

    private static int ClickTarget(string path)
    {
        Application.EnableVisualStyles();
        using (var form = new Form { Text = "LMReplacer click relay test", StartPosition = FormStartPosition.Manual,
            Bounds = new Rectangle(80, 80, 520, 350), Opacity = 0.95 })
        using (var focus = new TextBox { Bounds = new Rectangle(20, 20, 400, 40) })
        using (var probe = new ClickProbe { Bounds = new Rectangle(20, 90, 400, 160) })
        using (var overlay = new ClickThroughOverlay())
        {
            form.Controls.Add(focus);
            form.Controls.Add(probe);
            form.Shown += (s, e) =>
            {
                focus.Focus();
                Point point = probe.PointToScreen(new Point(100, 50));
                overlay.Bounds = new Rectangle(point.X - 15, point.Y - 15, 30, 30);
                overlay.Show(form);
                PublishTargetInfo(path, new[] { form.Handle.ToInt64().ToString(), focus.Handle.ToInt64().ToString(),
                    probe.Handle.ToInt64().ToString(), point.X.ToString(), point.Y.ToString(), overlay.Handle.ToInt64().ToString() });
            };
            Application.Run(form);
        }
        return 0;
    }

    private sealed class ClickThroughOverlay : Form
    {
        public ClickThroughOverlay()
        {
            FormBorderStyle = FormBorderStyle.None;
            StartPosition = FormStartPosition.Manual;
            ShowInTaskbar = false;
            BackColor = Color.LightBlue;
            Opacity = 0.25;
            TopMost = true;
        }
        protected override bool ShowWithoutActivation => true;
        protected override CreateParams CreateParams
        {
            get { var value = base.CreateParams; value.ExStyle |= WindowManager.WS_EX_TRANSPARENT | WindowManager.WS_EX_NOACTIVATE | WindowManager.WS_EX_TOOLWINDOW; return value; }
        }
    }

    private sealed class ClickProbe : Control
    {
        private int downs, ups;
        private int delayNext;
        protected override void WndProc(ref System.Windows.Forms.Message m)
        {
            if (m.Msg == 0x8001) { m.Result = new IntPtr(downs); return; }
            if (m.Msg == 0x8002) { m.Result = new IntPtr(ups); return; }
            if (m.Msg == 0x8003) { delayNext = m.WParam == IntPtr.Zero ? 650 : m.WParam.ToInt32(); return; }
            if (m.Msg == 0x0201)
            {
                if (delayNext > 0) { int delay = delayNext; delayNext = 0; Thread.Sleep(delay); }
                downs++;
                Focus(); // Exercise a real target control's self-focusing behavior.
            }
            if (m.Msg == 0x0202) ups++;
            base.WndProc(ref m);
        }
    }

    private static void ClickThrough(MainPanelControlForm panel, ActionBoundary actions, string output)
    {
        IntPtr previousForeground = WindowManager.GetForegroundWindow();
        IntPtr previousFocus = WindowManager.GetFocusedControlHandle();
        Point previousPointer = Cursor.Position;
        string path = Path.Combine(output, "click-target.txt");
        using (var target = Process.Start(new ProcessStartInfo(Application.ExecutablePath, "--click-target \"" + path + "\"")
            { UseShellExecute = false }))
        {
            try
            {
                var watch = Stopwatch.StartNew();
                while (!File.Exists(path))
                {
                    if (target.HasExited || watch.ElapsedMilliseconds > 10000) throw new Exception("Click target did not start.");
                    Application.DoEvents(); Thread.Sleep(10);
                }
                string[] values = File.ReadAllLines(path);
                IntPtr root = new IntPtr(long.Parse(values[0])), focus = new IntPtr(long.Parse(values[1]));
                IntPtr probe = new IntPtr(long.Parse(values[2]));
                Point point = new Point(int.Parse(values[3]), int.Parse(values[4]));
                watch.Restart();
                while (watch.ElapsedMilliseconds < 250) { Application.DoEvents(); Thread.Sleep(5); }
                // SWP_NOACTIVATE also lets this verify relay to a background external window.
                WindowManager.SetTopmost(root, true);
                IntPtr overlay = new IntPtr(long.Parse(values[5]));
                Check((GetWindowLong(root, -20) & 0x00080020) == 0x00080000,
                    "Interactive layered external client remains a valid relay target");
                Check((GetWindowLong(overlay, -20) & 0x00080020) == 0x00080020
                    && WindowFromPoint(point) == probe, "External layered overlay lets native mouse input reach the client beneath it");
                IntPtr expectedForeground = WindowManager.GetForegroundWindow();
                IntPtr expectedFocus = WindowManager.GetFocusedControlHandle();
                Check(expectedForeground != IntPtr.Zero, "Initial foreground window is known");
                for (int repeat = 0; repeat < 3; repeat++)
                {
                    WindowManager.ForwardLeftClickWithoutActivation(point);
                    Check(SendMessage(probe, 0x8001, IntPtr.Zero, IntPtr.Zero).ToInt32() == repeat + 1
                        && SendMessage(probe, 0x8002, IntPtr.Zero, IntPtr.Zero).ToInt32() == repeat + 1,
                        "External client receives exactly one balanced click: " + repeat);
                    Check(WindowManager.IsPasteTargetActive(expectedForeground, expectedFocus), "Self-focusing target preserves original foreground and child: " + repeat);
                }

                var window = Window(panel, MainPanelMenuButton.Ocr);
                var button = Field<FixedBorderButton>(panel, "_btnOcr");
                window.Bounds = new Rectangle(point.X - 80, point.Y - 15, 180, 30);
                WindowManager.SetTopmost(window.Handle, true);
                Point local = button.PointToClient(point);
                Cursor.Position = point;
                Application.DoEvents();
                Check(WindowFromPoint(point) == button.Handle, "Action button covers the external click target");
                int executions = actions.Executions;
                int delivered = SendMessage(probe, 0x8002, IntPtr.Zero, IntPtr.Zero).ToInt32();
                // Native mouse messages exercise the real control's click path; no global mouse injection.
                Action click = () =>
                {
                    IntPtr coordinates = new IntPtr((local.Y << 16) | (local.X & 0xffff));
                    SendMessage(button.Handle, 0x0201, new IntPtr(1), coordinates);
                    SendMessage(button.Handle, 0x0202, IntPtr.Zero, coordinates);
                    Application.DoEvents();
                };
                actions.SetLeftClickThrough(MainPanelMenuButton.Ocr, false);
                click();
                Check(actions.Executions == executions + 1 && SendMessage(probe, 0x8002, IntPtr.Zero, IntPtr.Zero).ToInt32() == delivered,
                    "Blocked mouse click executes only the panel action");
                actions.SetLeftClickThrough(MainPanelMenuButton.Ocr, true);
                click();
                int relayedClicks = SendMessage(probe, 0x8002, IntPtr.Zero, IntPtr.Zero).ToInt32();
                Check(actions.Executions == executions + 2 && relayedClicks == delivered + 1,
                    "Pass-through mouse click executes the panel action and one external click"
                    + " (actions " + actions.Executions + "/" + (executions + 2)
                    + ", external clicks " + relayedClicks + "/" + (delivered + 1) + ")");
                Check(WindowManager.IsPasteTargetActive(expectedForeground, expectedFocus), "Passed action click retains original child focus");
                button.PerformClick();
                Check(actions.Executions == executions + 3 && SendMessage(probe, 0x8002, IntPtr.Zero, IntPtr.Zero).ToInt32() == delivered + 1,
                    "Programmatic action does not relay a mouse click");
                IntPtr coordinatesOutside = new IntPtr((button.Height + 5) << 16 | (button.Width + 5));
                SendMessage(button.Handle, 0x0201, new IntPtr(1), new IntPtr((local.Y << 16) | local.X));
                SendMessage(button.Handle, 0x0202, IntPtr.Zero, coordinatesOutside);
                SendMessage(button.Handle, 0x0204, new IntPtr(2), IntPtr.Zero);
                SendMessage(button.Handle, 0x0205, IntPtr.Zero, IntPtr.Zero);
                Check(actions.Executions == executions + 3 && SendMessage(probe, 0x8002, IntPtr.Zero, IntPtr.Zero).ToInt32() == delivered + 1,
                    "Canceled outside release and right click never execute or relay");
                button.Enabled = false;
                click();
                Check(SendMessage(probe, 0x8002, IntPtr.Zero, IntPtr.Zero).ToInt32() == delivered + 1,
                    "Disabled action button never relays");
                button.Enabled = true;
                Check(((FixedBorderButton)Grip(panel, MainPanelMenuButton.Ocr)).BeforeLeftMouseClick == null
                    && Field<FixedBorderButton>(panel, "_btnDockToggle").BeforeLeftMouseClick == null,
                    "Move grips and header controls never relay");
                var selector = Field<List<PromptDropDownButton>>(panel, "_promptSelectors")[0];
                Check(selector.CanRelayClick, "Entire prompt button participates in the configured action click relay");
                actions.SetLeftClickThrough(MainPanelMenuButton.Ocr, false);
                NativePerButtonRelay(panel, actions, point, probe, MainPanelMenuButton.Ocr, button,
                    MainPanelMenuButton.AutoSelect, Field<FixedBorderButton>(panel, "_btnAuto"));
                var selectors = Field<List<PromptDropDownButton>>(panel, "_promptSelectors");
                NativePerButtonRelay(panel, actions, point, probe, MainPanelMenuButton.ManualPrompt1, selectors[0],
                    MainPanelMenuButton.ManualPrompt4, selectors[3]);

                bool failed = false;
                try { WindowManager.ForwardLeftClickWithoutActivation(new Point(int.MinValue, int.MinValue)); }
                catch (InvalidOperationException) { failed = true; }
                Check(failed, "Unavailable target fails visibly rather than injecting elsewhere");
                SendMessage(probe, 0x8003, IntPtr.Zero, IntPtr.Zero);
                bool slowCompleted = WindowManager.ForwardLeftClickWithoutActivation(point);
                Check(slowCompleted && WindowManager.IsPasteTargetActive(expectedForeground, expectedFocus),
                    "A successful 650ms client handler no longer causes a false failure");
                SendMessage(probe, 0x8003, new IntPtr(2500), IntPtr.Zero);
                watch.Restart();
                bool completed = WindowManager.ForwardLeftClickWithoutActivation(point);
                Check(!completed && watch.ElapsedMilliseconds < 3500, "Hung target reports unconfirmed completion without retry or a false delivery error");
                // Pump while the isolated target finishes the already-dispatched message.
                watch.Restart();
                while (watch.ElapsedMilliseconds < 2800) { Application.DoEvents(); Thread.Sleep(5); }
                Check(SendMessage(probe, 0x8002, IntPtr.Zero, IntPtr.Zero).ToInt32()
                    >= SendMessage(probe, 0x8001, IntPtr.Zero, IntPtr.Zero).ToInt32(), "Timed-out down receives a cleanup release after target recovery");
                WindowManager.TryRestoreForegroundWindow(expectedForeground, expectedFocus);
                WindowManager.ForwardLeftClickWithoutActivation(point);
                Check(WindowManager.IsPasteTargetActive(expectedForeground, expectedFocus), "Relay recovers after unavailable/hung-target failure");
            }
            finally
            {
                actions.SetLeftClickThrough(MainPanelMenuButton.Ocr, false);
                if (!target.HasExited) { target.CloseMainWindow(); target.WaitForExit(3000); }
                Cursor.Position = previousPointer;
                WindowManager.TryRestoreForegroundWindow(previousForeground, previousFocus);
            }
        }
    }

    private static void NativePerButtonRelay(MainPanelControlForm panel, ActionBoundary actions, Point point, IntPtr probe,
        MainPanelMenuButton firstId, FixedBorderButton first, MainPanelMenuButton secondId, FixedBorderButton second)
    {
        Rectangle firstBounds = first.FindForm().Bounds, secondBounds = second.FindForm().Bounds;
        int delivered = SendMessage(probe, 0x8002, IntPtr.Zero, IntPtr.Zero).ToInt32(), executions = actions.Executions;
        IntPtr foreground = WindowManager.GetForegroundWindow(), focus = WindowManager.GetFocusedControlHandle();
        try
        {
            Field<ContextMenuStrip>(panel, "_menuContext").Close();
            first.FindForm().Bounds = second.FindForm().Bounds = new Rectangle(point.X - 80, point.Y - 15, 180, 30);
            Action<FixedBorderButton> click = button =>
            {
                WindowManager.SetTopmost(button.FindForm().Handle, preserveOwnerZOrder: true);
                Application.DoEvents();
                Check(WindowFromPoint(point) == button.Handle, "Independent relay fixture exposes the clicked button: " + button.Text);
                Point local = button.PointToClient(point);
                IntPtr coordinates = new IntPtr((local.Y << 16) | (local.X & 0xffff));
                SendMessage(button.Handle, 0x0201, (IntPtr)1, coordinates);
                SendMessage(button.Handle, 0x0202, IntPtr.Zero, coordinates);
                Application.DoEvents();
            };
            actions.SetLeftClickThrough(firstId, true); actions.SetLeftClickThrough(secondId, false);
            click(second);
            Check(SendMessage(probe, 0x8002, IntPtr.Zero, IntPtr.Zero).ToInt32() == delivered,
                "A second button stays blocked while the first permits relay: " + secondId);
            click(first);
            Check(SendMessage(probe, 0x8002, IntPtr.Zero, IntPtr.Zero).ToInt32() == delivered + 1,
                "Only the opted-in first button relays exactly once: " + firstId);
            actions.SetLeftClickThrough(firstId, false); actions.SetLeftClickThrough(secondId, true);
            click(first);
            Check(SendMessage(probe, 0x8002, IntPtr.Zero, IntPtr.Zero).ToInt32() == delivered + 1,
                "The first button stays blocked after reversing independent choices: " + firstId);
            click(second);
            Check(SendMessage(probe, 0x8002, IntPtr.Zero, IntPtr.Zero).ToInt32() == delivered + 2 && actions.Executions == executions + 4,
                "The opted-in second button relays once and all four actions execute once: " + secondId
                + " actions=" + actions.Executions + "/" + (executions + 4)
                + " clicks=" + SendMessage(probe, 0x8002, IntPtr.Zero, IntPtr.Zero) + "/" + (delivered + 2));
            Check(WindowManager.IsPasteTargetActive(foreground, focus), "Independent relay choices retain external focus");
        }
        finally
        {
            actions.SetLeftClickThrough(firstId, false); actions.SetLeftClickThrough(secondId, false);
            first.FindForm().Bounds = firstBounds; second.FindForm().Bounds = secondBounds;
        }
    }

    private static void Model()
    {
        Check((int)MainPanelMenuButton.Red == 4 && (int)MainPanelMenuButton.Settings == 9
            && (int)MainPanelMenuButton.ManualPrompt4 == 10, "Legacy identities retained");
        var order = MainPanelSettings.NormalizeMenuButtonOrder(new[] { MainPanelMenuButton.Ocr, MainPanelMenuButton.Ocr, (MainPanelMenuButton)999 });
        Check(order.Count == 17 && order.Distinct().Count() == 17 && order.First() == MainPanelMenuButton.Ocr, "Malformed order normalizes all seventeen IDs");
        var settings = new MainPanelSettings { ManualPromptCount = 10, ManualPromptIds = Enumerable.Range(0, 10).Select(i => "id" + i).ToList(),
            DetachedButtons = new List<MainPanelDetachedButton> { new MainPanelDetachedButton { Button = MainPanelMenuButton.ManualPrompt4, Width = 71, Height = 27 } } };
        settings.SetMenuButtonVisible(MainPanelMenuButton.ManualPrompt3, false);
        Check(settings.ManualPromptCount == 9 && settings.ManualPromptIds[2] == "id3" && settings.ManualPromptIds[8] == "id9", "Middle deletion compacts ten selections");
        Check(settings.DetachedButtons.Single().Button == MainPanelMenuButton.ManualPrompt3
            && settings.DetachedButtons[0].Width == 71 && settings.DetachedButtons[0].Height == 27, "Geometry compacts across noncontiguous numeric IDs");
        Check(MainPanelSettings.NormalizeManualPromptCount(99) == 10 && MainPanelSettings.NormalizeManualPromptCount(-1) == 0
            && MainPanelSettings.NormalizeManualPromptCount(null) == 1, "Count clamps invalid and missing settings");
        var copy = (MainPanelSettings)Call(settings, "Copy");
        copy.DetachedButtons[0].Width = 123;
        Check(settings.DetachedButtons[0].Width == 71, "Geometry clone does not mutate live settings");
    }

    private static void Icons(ActionBoundary actions, string output)
    {
        foreach (CaptureOverlayColor color in Enum.GetValues(typeof(CaptureOverlayColor)))
        using (var overlay = new MainPanelOverlayForm(actions, color))
        {
            overlay.Size = overlay.MinimumSize;
            Check(overlay.GetCaptureBoundsOnScreen().Size == new Size(20, 20), "Scanner removal preserves the previous minimum capture size: " + color);
            overlay.SetCaptureBoundsOnScreen(new Rectangle(400, 200, 200, 120));
            overlay.Show();
            Check(overlay.Controls.Count == 1, "Overlay contains no corner scanner: " + color);
            overlay.ApplyLayoutLock(true);
            var area = overlay.GetCaptureBoundsOnScreen();
            using (var image = new Bitmap(overlay.Width, overlay.Height))
            {
                overlay.DrawToBitmap(image, overlay.ClientRectangle);
                Point corner = overlay.PointToClient(area.Location);
                Check(image.GetPixel(corner.X, corner.Y).ToArgb() == Color.Magenta.ToArgb(), "Removed scanner leaves capture interior transparent: " + color);
            }
        }
        using (var marker = new MainPanelPinnedTargetMarkerForm())
        using (var bitmap = new Bitmap(marker.Width, marker.Height))
        {
            marker.DrawToBitmap(bitmap, marker.ClientRectangle);
            Check(bitmap.GetPixel(12, 18).ToArgb() == Color.DeepPink.ToArgb()
                && bitmap.GetPixel(11, 18).ToArgb() == Color.Magenta.ToArgb()
                && bitmap.GetPixel(13, 18).ToArgb() == Color.Magenta.ToArgb(), "Pink pin stem is exactly one physical pixel");
            bitmap.Save(Path.Combine(output, "pin-preview.png"));
        }
    }

    private sealed class ActionBoundary : IMainPanelViewActions, IDisposable
    {
        public MainPanelSettings Settings = new MainPanelSettings();
        public MainPanelControlForm Panel;
        public int Commits;
        public int Executions;
        public readonly List<Guid> EditedPrompts = new List<Guid>();
        public readonly List<KeyValuePair<int, string>> Selections = new List<KeyValuePair<int, string>>();
        public bool FailSave;
        public bool IsPinned => Settings.CapturePanelPinned;
        public bool IsLayoutLocked => Settings.LayoutLocked;
        public void Apply() => Panel.ApplyViewState(new MainPanelViewState
        {
            IsPinned = IsPinned, IsLayoutLocked = IsLayoutLocked,
            ShowAutoSelect = MainPanelSettings.ResolveVisibility(Settings.ShowAutoSelect),
            ManualPromptRowCount = MainPanelSettings.NormalizeManualPromptCount(Settings.ManualPromptCount),
            ShowRgb = MainPanelSettings.ResolveVisibility(Settings.ShowRgb), ShowRed = Settings.IsColorButtonVisible(CaptureOverlayColor.Red),
            ShowGreen = Settings.IsColorButtonVisible(CaptureOverlayColor.Green), ShowBlue = Settings.IsColorButtonVisible(CaptureOverlayColor.Blue),
            ShowOcr = MainPanelSettings.ResolveVisibility(Settings.ShowOcr), ShowStt = MainPanelSettings.ResolveVisibility(Settings.ShowStt),
            MenuButtonOrder = Settings.MenuButtonOrder, DetachedButtons = Settings.DetachedButtons, ButtonAppearances = Settings.ButtonAppearances,
            AutoShortcut = "Ctrl + A", RedShortcut = "Ctrl + Shift + W",
            OcrEnabled = true, AutoEnabled = true, ManualEnabled = true, PromptSelectionEnabled = true, SettingsEnabled = true,
            MoveEnabled = !IsLayoutLocked, PinnedToggleEnabled = true, CloseEnabled = true, RecordEnabled = true
        });
        public void ToggleLayoutLock()
        {
            if (!Settings.LayoutLocked) Settings.MenuButtonOrder = Panel.GetMenuButtonOrderByPosition();
            Settings.DetachedButtons = Panel.GetMenuButtonGeometry();
            Settings.LayoutLocked = !Settings.LayoutLocked;
            Apply();
        }
        public void UpdateMenuLayout(List<MainPanelMenuButton> order, List<MainPanelDetachedButton> detached)
        {
            if (IsLayoutLocked) return;
            if (FailSave) throw new IOException("Simulated settings write failure.");
            Settings.MenuButtonOrder = order;
            Settings.DetachedButtons = detached;
            Commits++;
            Apply();
        }
        public void SetLeftClickThrough(MainPanelMenuButton button, bool enabled)
        {
            var options = Settings.GetButtonAppearance(button);
            options.LeftClickThrough = enabled;
            SetMenuButtonAppearance(options);
        }
        public void SetMenuButtonAppearance(MainPanelButtonAppearance appearance)
        {
            if (FailSave) throw new IOException("Simulated settings write failure.");
            Settings.SetButtonAppearance(appearance);
            Apply();
        }
        public void SetMenuButtonVisible(MainPanelMenuButton button, bool visible, MainPanelDetachedButton placement = null)
        {
            Settings.DetachedButtons = Panel.GetMenuButtonGeometry();
            Settings.SetMenuButtonVisible(button, visible);
            if (visible && placement != null)
                Settings.DetachedButtons = Settings.DetachedButtons.Where(item => item.Button != button).Concat(new[] { placement }).ToList();
            Apply();
        }
        public void BeginMoveControlPanel() { }
        public void BeginSelectOverlayCaptureArea(CaptureOverlayColor color) { }
        public Task TogglePinnedAsync() { Settings.CapturePanelPinned = !IsPinned; Apply(); return Task.CompletedTask; }
        public void RequestClose(bool shutdown = false) { }
        public Task CopyLastSessionLogAsync() => Task.CompletedTask;
        public Task RunOcrAsync() { Executions++; return Task.CompletedTask; }
        public Task RunOcrAsync(CaptureOverlayColor color) => RunOcrAsync();
        public Task RunAutoPromptAsync() => RunOcrAsync();
        public Task ToggleRecordingAsync() => RunOcrAsync();
        public void OpenSettings() { Executions++; }
        public void EditPrompt(Guid promptId) { EditedPrompts.Add(promptId); }
        public Task RunManualPromptAsync(string promptId) => RunOcrAsync();
        public void ManualPromptSelectionChanged(int index, string id) { Selections.Add(new KeyValuePair<int, string>(index, id)); }
        public void Dispose() { }
    }
}
