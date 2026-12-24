using System;
using System.Diagnostics;
using System.Collections.Generic;
using System.Linq;
using System.IO;
using System.Text;
using System.Threading;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Automation;
using Newtonsoft.Json;

namespace LMReplacer
{
    internal static class PinnedControlTextWorker
    {
        private sealed class PinnedControlReadException : Exception
        {
            public bool CanRecaptureAtPoint { get; }
            public PinnedControlReadException(string message, bool canRecaptureAtPoint = false) : base(message)
            { CanRecaptureAtPoint = canRecaptureAtPoint; }
        }

        private const int MaximumTextLength = 1000000;

        [DllImport("user32.dll")]
        private static extern bool SetProcessDPIAware();

        public static void Run()
        {
            // This entry point precedes WinForms startup, so App.config DPI setup has not run.
            SetProcessDPIAware();
            string requestJson;
            using (var input = new StreamReader(Console.OpenStandardInput(), Encoding.UTF8))
                requestJson = input.ReadLine();
            PinnedControlResponse response = null;
            var thread = new Thread(() =>
            {
                string operation = "request";
                PinnedControlOperation operationKind = PinnedControlOperation.Capture;
                try
                {
                    var request = JsonConvert.DeserializeObject<PinnedControlRequest>(requestJson);
                    if (request == null) throw new PinnedControlReadException("pin 읽기 요청이 없습니다.");
                    operation = request.Operation.ToString().ToLowerInvariant();
                    operationKind = request.Operation;
                    switch (request.Operation)
                    {
                        case PinnedControlOperation.Capture: response = Capture(request); break;
                        case PinnedControlOperation.Read: response = Read(request.Target); break;
                        case PinnedControlOperation.ReadSelection: response = ReadSelection(new IntPtr(request.FocusedHandle)); break;
                        case PinnedControlOperation.Restore: response = Restore(request.Target, false); break;
                        case PinnedControlOperation.ReadWithRestore: response = Restore(request.Target, true); break;
                        case PinnedControlOperation.Recapture: response = Recapture(request.Target, false); break;
                        case PinnedControlOperation.ReadWithRecapture: response = Recapture(request.Target, true); break;
                        default: throw new PinnedControlReadException("pin 작업 종류가 올바르지 않습니다.");
                    }
                }
                catch (Exception ex)
                {
                    // Provider exceptions can contain control names or values. Return only a classified message.
                    string error = ex is ElementNotAvailableException
                        ? "pin 컨트롤이 닫혔거나 다시 생성됐습니다. pin을 다시 지정하세요."
                        : ex is PinnedControlReadException ? ex.Message
                        : "pin 컨트롤을 읽을 수 없습니다. 대상 앱의 접근 권한과 UI Automation 지원을 확인하세요.";
                    if (operationKind == PinnedControlOperation.ReadSelection && !(ex is PinnedControlReadException))
                        error = "대상 앱에서 선택한 텍스트를 직접 읽을 수 없습니다.";
                    response = new PinnedControlResponse
                    {
                        Error = error + " [" + operation + ", " + ex.GetType().Name + ", 0x" + ex.HResult.ToString("X8") +
                            (ex is System.ComponentModel.Win32Exception native ? ", native=" + native.NativeErrorCode : "") + "]",
                        CanRecaptureAtPoint = (operationKind == PinnedControlOperation.Restore || operationKind == PinnedControlOperation.ReadWithRestore) &&
                            ((ex as PinnedControlReadException)?.CanRecaptureAtPoint == true || ex is ElementNotAvailableException ||
                            ex is ArgumentException || ex is COMException || ex is System.ComponentModel.Win32Exception ||
                            (ex is InvalidOperationException && !(ex is PinnedControlReadException)))
                    };
                }
            });
            thread.SetApartmentState(ApartmentState.MTA);
            thread.Start();
            thread.Join();
            using (var output = new StreamWriter(Console.OpenStandardOutput(), new UTF8Encoding(false)))
                output.WriteLine(JsonConvert.SerializeObject(response));
        }

        private static PinnedControlResponse ReadSelection(IntPtr focused)
        {
            if (focused == IntPtr.Zero || WindowManager.GetFocusedControlHandle() != focused)
                throw new PinnedControlReadException("입력 창이 변경됐습니다.");

            AutomationElement element = AutomationElement.FocusedElement;
            if (element != null && element.Current.IsPassword)
                return new PinnedControlResponse { SelectionBlocked = true };
            if (element == null || new IntPtr(element.Current.NativeWindowHandle) != focused ||
                !element.TryGetCurrentPattern(TextPattern.Pattern, out object pattern))
                throw new PinnedControlReadException("이 입력 창에서 선택 영역을 직접 읽을 수 없습니다.");

            var ranges = ((TextPattern)pattern).GetSelection();
            if (ranges == null || ranges.Length > 1)
                throw new PinnedControlReadException("하나의 선택 영역을 확인할 수 없습니다.");

            string text = ranges.Length == 0 ? string.Empty : ranges[0].GetText(MaximumTextLength + 1);
            if (text == null || text.Length > MaximumTextLength || WindowManager.GetFocusedControlHandle() != focused)
                throw new PinnedControlReadException("선택 영역의 길이 또는 입력 창을 확인할 수 없습니다.");
            return new PinnedControlResponse { Text = text };
        }

        private static PinnedControlResponse Capture(PinnedControlRequest request)
        {
            IntPtr root = new IntPtr(request.RootHandle);
            Point point = new Point(request.X, request.Y);
            AutomationElement element = CaptureElement(root, point);
            return new PinnedControlResponse { Target = CreateReference(root, AutomationElement.FromHandle(root), element, point) };
        }

        private static AutomationElement CaptureElement(IntPtr root, Point point)
        {
            int processId = WindowManager.GetWindowProcessId(root);
            if (processId == 0 || processId == Process.GetCurrentProcess().Id)
                throw new PinnedControlReadException("pin 대상 창이 없습니다.");

            AutomationElement rootElement = AutomationElement.FromHandle(root);
            AutomationElement element = AutomationElement.FromPoint(point);
            // A label/text fragment can be nested within the actual editable control.
            if (element != null && element.Current.ControlType == ControlType.Text)
            {
                AutomationElement parent = TreeWalker.ControlViewWalker.GetParent(element);
                if (parent != null && (parent.Current.ControlType == ControlType.Edit || parent.Current.ControlType == ControlType.Document)
                    && BelongsTo(parent, rootElement, root))
                    element = parent;
            }
            if (element == null || !BelongsTo(element, rootElement, root))
                throw new PinnedControlReadException("클릭한 컨트롤과 pin 창의 연결을 확인할 수 없습니다. " +
                    "창=" + root.ToInt64().ToString("X") + ", 컨트롤=" +
                    (element == null ? "none" : element.Current.NativeWindowHandle.ToString("X")) +
                    ", 위치=" + point.X + "/" + point.Y);

            return element;
        }

        private static PinnedControlReference CreateReference(IntPtr root, AutomationElement rootElement, AutomationElement element, Point? capturePoint = null)
        {
            if (!WindowManager.TryGetWindowIdentity(root, out string processName, out string title))
                throw new PinnedControlReadException("pin 대상 창이 없습니다.");
            using (var process = Process.GetProcessById(WindowManager.GetWindowProcessId(root)))
            {
                var reference = new PinnedControlReference
                {
                    RootHandle = root.ToInt64(),
                    ProcessId = process.Id,
                    ElementProcessId = element.Current.ProcessId,
                    ProcessStartedUtcTicks = process.StartTime.ToUniversalTime().Ticks,
                    NativeHandle = element.Current.NativeWindowHandle,
                    RuntimeId = element.GetRuntimeId(),
                    ProcessName = processName,
                    WindowTitle = title,
                    WindowClass = NormalizeClassName(rootElement.Current.ClassName),
                    Control = GetIdentity(element),
                    Ancestors = GetAncestors(element, rootElement)
                };
                if (!WindowManager.TryGetWindowBounds(root, out System.Drawing.Rectangle bounds))
                    throw new PinnedControlReadException("pin 대상 창의 좌표를 확인할 수 없습니다.");
                if (!capturePoint.HasValue)
                {
                    Rect controlBounds = element.Current.BoundingRectangle;
                    if (!controlBounds.IsEmpty)
                    {
                        Point center = new Point(controlBounds.Left + controlBounds.Width / 2, controlBounds.Top + controlBounds.Height / 2);
                        if (!double.IsNaN(center.X) && !double.IsInfinity(center.X) && !double.IsNaN(center.Y) && !double.IsInfinity(center.Y) &&
                            center.X >= bounds.Left && center.X < bounds.Right && center.Y >= bounds.Top && center.Y < bounds.Bottom)
                            capturePoint = center;
                    }
                }
                if (capturePoint.HasValue)
                {
                    if (capturePoint.Value.X < bounds.Left || capturePoint.Value.X >= bounds.Right ||
                        capturePoint.Value.Y < bounds.Top || capturePoint.Value.Y >= bounds.Bottom)
                        throw new PinnedControlReadException("pin 좌표가 대상 창 밖에 있습니다. pin을 다시 지정하세요.");
                    reference.WindowOffsetX = (int)(capturePoint.Value.X - bounds.Left);
                    reference.WindowOffsetY = (int)(capturePoint.Value.Y - bounds.Top);
                }
                return reference;
            }
        }

        private static string NormalizeClassName(string className)
        {
            string value = className ?? string.Empty;
            // WinForms app-domain suffixes change across process restarts.
            int suffix = value.StartsWith("WindowsForms10.", StringComparison.Ordinal) ? value.IndexOf(".app.", StringComparison.Ordinal) : -1;
            return suffix < 0 ? value : value.Substring(0, suffix);
        }

        private static PinnedControlIdentity GetIdentity(AutomationElement element)
        {
            var current = element.Current;
            return new PinnedControlIdentity
            {
                AutomationId = current.AutomationId ?? string.Empty,
                ClassName = NormalizeClassName(current.ClassName),
                FrameworkId = current.FrameworkId ?? string.Empty,
                ControlTypeId = current.ControlType.Id
            };
        }

        private static PinnedControlIdentity[] GetAncestors(AutomationElement element, AutomationElement root)
        {
            var ancestors = new List<PinnedControlIdentity>();
            if (Automation.Compare(element, root)) return ancestors.ToArray();
            for (int depth = 0; depth < 64; depth++)
            {
                element = TreeWalker.RawViewWalker.GetParent(element);
                if (element == null) return null;
                if (Automation.Compare(element, root)) return ancestors.ToArray();
                ancestors.Add(GetIdentity(element));
            }
            return null;
        }

        private static bool MatchesIdentity(AutomationElement element, PinnedControlIdentity identity)
        {
            var current = GetIdentity(element);
            return current.ControlTypeId == identity.ControlTypeId && current.AutomationId == identity.AutomationId &&
                current.ClassName == identity.ClassName && current.FrameworkId == identity.FrameworkId;
        }

        private static bool MatchesAncestors(AutomationElement element, AutomationElement root, PinnedControlIdentity[] saved)
        {
            if (saved == null) return true; // Some native popup providers expose a different logical root.
            PinnedControlIdentity[] current = GetAncestors(element, root);
            return current != null && current.Length == saved.Length && current.Zip(saved, (a, b) =>
                a.ControlTypeId == b.ControlTypeId && a.AutomationId == b.AutomationId &&
                a.ClassName == b.ClassName && a.FrameworkId == b.FrameworkId).All(match => match);
        }

        private static bool BelongsTo(AutomationElement element, AutomationElement root, IntPtr nativeRoot)
        {
            for (int depth = 0; element != null && depth < 64; depth++)
            {
                // Prefer the nearest native HWND. A provider's logical UIA parent may be
                // the main PACS window even when this control lives in a separate worklist.
                int nativeHandle = element.Current.NativeWindowHandle;
                if (nativeHandle != 0)
                    return WindowManager.GetTopLevelWindow(new IntPtr(nativeHandle)) == nativeRoot;
                if (Automation.Compare(element, root)) return true;
                element = TreeWalker.RawViewWalker.GetParent(element);
            }
            return false;
        }

        private static AutomationElement ResolveExact(PinnedControlReference target)
        {
            if (target == null) return null;
            IntPtr root = new IntPtr(target.RootHandle);
            if (target.RuntimeId == null || target.RuntimeId.Length == 0 ||
                WindowManager.GetWindowProcessId(root) != target.ProcessId ||
                !WindowManager.IsWindowAvailableOnCurrentDesktop(root))
                return null;
            using (var process = Process.GetProcessById(target.ProcessId))
            {
                if (process.StartTime.ToUniversalTime().Ticks != target.ProcessStartedUtcTicks)
                    return null;
            }

            AutomationElement rootElement = AutomationElement.FromHandle(root);
            AutomationElement anchor = target.NativeHandle == 0
                ? rootElement : AutomationElement.FromHandle(new IntPtr(target.NativeHandle));
            AutomationElement element = anchor.FindFirst(TreeScope.Subtree,
                new PropertyCondition(AutomationElement.RuntimeIdProperty, target.RuntimeId));

            if (element == null || !element.GetRuntimeId().SequenceEqual(target.RuntimeId)
                || element.Current.ProcessId != target.ElementProcessId || !BelongsTo(element, rootElement, root))
                return null;
            return element;
        }

        private static void ValidateReadable(AutomationElement element, bool canRecaptureAtPoint = false)
        {
            if (element.Current.IsPassword)
                throw new PinnedControlReadException("비밀번호 컨트롤은 {pin}으로 읽을 수 없습니다.");
            if (!element.TryGetCurrentPattern(ValuePattern.Pattern, out object value) &&
                !element.TryGetCurrentPattern(TextPattern.Pattern, out object document))
                throw new PinnedControlReadException("pin 컨트롤이 텍스트 읽기를 지원하지 않습니다. 텍스트박스에 pin을 지정하세요.", canRecaptureAtPoint);
        }

        private static PinnedControlResponse Read(PinnedControlReference target)
        {
            AutomationElement element = ResolveExact(target);
            if (element == null)
                throw new PinnedControlReadException("pin 컨트롤이 닫혔거나 다시 생성됐습니다. pin을 다시 지정하세요.");
            return new PinnedControlResponse { Text = ReadText(element) };
        }

        private static string ReadText(AutomationElement element)
        {
            ValidateReadable(element);
            string text;
            if (element.TryGetCurrentPattern(ValuePattern.Pattern, out object value))
                text = ((ValuePattern)value).Current.Value;
            else if (element.TryGetCurrentPattern(TextPattern.Pattern, out object document))
                text = ((TextPattern)document).DocumentRange.GetText(MaximumTextLength + 1);
            else
                throw new PinnedControlReadException("pin 컨트롤이 텍스트 읽기를 지원하지 않습니다. 텍스트박스에 pin을 지정하세요.");
            if (text != null && text.Length > MaximumTextLength)
                throw new PinnedControlReadException("pin 텍스트가 최대 길이(1,000,000자)를 초과했습니다.");
            return text ?? string.Empty;
        }

        private static bool IsValidIdentity(PinnedControlIdentity identity)
        {
            // Touch a built-in field before lookup: UIA registers identifiers lazily in this worker.
            return identity != null && identity.ControlTypeId >= ControlType.Button.Id &&
                ControlType.LookupById(identity.ControlTypeId) != null && identity.AutomationId != null &&
                identity.ClassName != null && identity.FrameworkId != null &&
                identity.AutomationId.Length <= 2048 && identity.ClassName.Length <= 2048 && identity.FrameworkId.Length <= 128;
        }

        private static PinnedControlResponse Restore(PinnedControlReference target, bool readText)
        {
            if (target == null || string.IsNullOrWhiteSpace(target.ProcessName) || target.ProcessName.Length > 260)
                throw new PinnedControlReadException("저장된 pin 창 식별 정보가 없습니다. pin을 다시 지정하세요.");
            if (string.IsNullOrWhiteSpace(target.WindowClass))
                throw new PinnedControlReadException("저장된 pin 창의 클래스 정보가 없습니다. pin을 다시 지정하세요.", true);
            if (!IsValidIdentity(target.Control) ||
                (target.Ancestors != null && (target.Ancestors.Length > 64 || target.Ancestors.Any(item => !IsValidIdentity(item)))))
                throw new PinnedControlReadException("저장된 pin 식별 정보가 없습니다. 텍스트박스에 pin을 다시 지정하세요.", true);

            AutomationElement element = null;
            try { element = ResolveExact(target); }
            catch (ElementNotAvailableException) { /* A stale provider anchor requires selector discovery below. */ }
            catch (ArgumentException) { /* The saved process or native handle has already disappeared. */ }
            IntPtr root = new IntPtr(target.RootHandle);
            AutomationElement rootElement = element == null ? null : AutomationElement.FromHandle(root);
            if (element != null && (!WindowManager.TryGetWindowIdentity(root, out string processName, out string title) ||
                !string.Equals(processName, target.ProcessName, StringComparison.OrdinalIgnoreCase) ||
                NormalizeClassName(rootElement.Current.ClassName) != target.WindowClass ||
                !MatchesIdentity(element, target.Control) || !MatchesAncestors(element, rootElement, target.Ancestors)))
                element = null;
            if (element == null)
            {
                if (target.Control.AutomationId.Length == 0 && target.Control.ClassName.Length == 0 && target.Control.FrameworkId.Length == 0)
                    throw new PinnedControlReadException("pin 컨트롤의 복원 식별 정보가 부족합니다. pin을 다시 지정하세요.", true);
                root = FindRestoreRoot(target);
                rootElement = AutomationElement.FromHandle(root);
                element = FindRestoreControl(target, rootElement, root);
            }
            ValidateReadable(element, true);
            var restored = CreateReference(root, rootElement, element);
            if (target.WindowOffsetX.HasValue && target.WindowOffsetY.HasValue)
            {
                restored.WindowOffsetX = target.WindowOffsetX;
                restored.WindowOffsetY = target.WindowOffsetY;
            }
            return new PinnedControlResponse
            {
                Target = restored,
                Text = readText ? ReadText(element) : null
            };
        }

        private static IntPtr FindRestoreRoot(PinnedControlReference target, bool requireWindowClass = true)
        {
            IntPtr original = new IntPtr(target.RootHandle);
            if (WindowManager.GetWindowProcessId(original) == target.ProcessId &&
                WindowManager.IsWindowAvailableOnCurrentDesktop(original))
            {
                using (var process = Process.GetProcessById(target.ProcessId))
                    if (process.StartTime.ToUniversalTime().Ticks == target.ProcessStartedUtcTicks &&
                        process.ProcessName.Equals(target.ProcessName, StringComparison.OrdinalIgnoreCase) &&
                        (!requireWindowClass || NormalizeClassName(AutomationElement.FromHandle(original).Current.ClassName) == target.WindowClass))
                        return original;
            }
            var roots = WindowManager.FindTopLevelWindows(target.ProcessName).Where(handle =>
                !requireWindowClass || NormalizeClassName(AutomationElement.FromHandle(handle).Current.ClassName) == target.WindowClass).ToList();
            var exactTitle = roots.Where(handle =>
                WindowManager.TryGetWindowIdentity(handle, out string process, out string title) &&
                string.Equals(title, target.WindowTitle, StringComparison.OrdinalIgnoreCase)).ToList();
            if (exactTitle.Count > 0) roots = exactTitle;
            if (roots.Count != 1)
                throw new PinnedControlReadException(roots.Count == 0
                    ? "pin 대상 앱/창을 찾지 못했습니다. 대상 창을 열면 자동 복원을 다시 시도합니다."
                    : "pin 대상 창 후보가 여러 개입니다. 텍스트박스에 pin을 다시 지정하세요.", true);
            return roots[0];
        }

        private static AutomationElement FindRestoreControl(PinnedControlReference target, AutomationElement rootElement, IntPtr root)
        {
            var elements = rootElement.FindAll(TreeScope.Subtree,
                new PropertyCondition(AutomationElement.ControlTypeProperty, ControlType.LookupById(target.Control.ControlTypeId)));
            if (elements.Count > 4096)
                throw new PinnedControlReadException("pin 대상 컨트롤 후보가 너무 많습니다. pin을 다시 지정하세요.", true);
            AutomationElement match = null;
            foreach (AutomationElement candidate in elements)
            {
                if (!MatchesIdentity(candidate, target.Control) || !BelongsTo(candidate, rootElement, root) ||
                    !MatchesAncestors(candidate, rootElement, target.Ancestors)) continue;
                if (match != null)
                    throw new PinnedControlReadException("pin 텍스트박스 후보가 여러 개입니다. pin을 다시 지정하세요.", true);
                match = candidate;
            }
            if (match == null)
                throw new PinnedControlReadException("pin 텍스트박스를 찾지 못했습니다. 자동 복원을 다시 시도하거나 pin을 다시 지정하세요.", true);
            return match;
        }

        private static PinnedControlResponse Recapture(PinnedControlReference target, bool readText)
        {
            if (target == null || string.IsNullOrWhiteSpace(target.ProcessName) || target.ProcessName.Length > 260 ||
                !target.WindowOffsetX.HasValue || !target.WindowOffsetY.HasValue)
                throw new PinnedControlReadException("저장된 pin 좌표 정보가 없습니다. pin을 다시 지정하세요.");
            IntPtr root = FindRestoreRoot(target, false);
            if (WindowManager.IsIconic(root) || !WindowManager.TryGetWindowBounds(root, out System.Drawing.Rectangle bounds))
                throw new PinnedControlReadException("pin 대상 창의 좌표를 확인할 수 없습니다. 대상 창을 복원한 뒤 다시 시도하세요.");
            int x = target.WindowOffsetX.Value, y = target.WindowOffsetY.Value;
            if (x < 0 || y < 0 || x >= bounds.Width || y >= bounds.Height)
                throw new PinnedControlReadException("저장된 pin 좌표가 대상 창 밖에 있습니다. pin을 다시 지정하세요.");
            Point point = new Point((long)bounds.Left + x, (long)bounds.Top + y);
            AutomationElement element = CaptureElement(root, point);
            ValidateReadable(element);
            return new PinnedControlResponse
            {
                Target = CreateReference(root, AutomationElement.FromHandle(root), element, point),
                Text = readText ? ReadText(element) : null,
                RecapturedAtPoint = true
            };
        }
    }
}
