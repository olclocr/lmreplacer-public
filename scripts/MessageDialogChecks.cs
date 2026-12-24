using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using LMReplacer;

internal static class MessageDialogChecks
{
    private static IEnumerable<Control> Controls(Control parent)
    {
        foreach (Control child in parent.Controls)
        {
            yield return child;
            foreach (Control nested in Controls(child)) yield return nested;
        }
    }

    private static void WithDialog(Action show, Action<Form, TextBox> inspect)
    {
        Exception failure = null;
        bool shown = false;
        using (var timer = new Timer { Interval = 100 })
        {
            timer.Tick += (sender, args) =>
            {
                var dialog = Application.OpenForms.Cast<Form>().FirstOrDefault(form => form.Modal);
                if (dialog == null) return;
                timer.Stop();
                shown = true;
                try
                {
                    var log = (TextBox)dialog.Controls.Find("diagnosticLog", true).Single();
                    inspect(dialog, log);
                }
                catch (Exception ex) { failure = ex; }
                finally { if (!dialog.IsDisposed && dialog.Visible) dialog.Close(); }
            };
            timer.Start();
            show();
        }
        if (failure != null) throw new Exception("Message dialog check failed", failure);
        if (!shown) throw new Exception("Expected a modal diagnostic dialog.");
    }

    private static Exception FixtureError()
    {
        try
        {
            throw new InvalidOperationException("Fixture error\nAuthorization: Bearer hidden-value",
                new ArgumentException("fixture cause\nOCR API request failed (Status: Forbidden).\nprivate-report"));
        }
        catch (InvalidOperationException ex) { return ex; }
    }

    public static void Run(Action<bool, string> check)
    {
        const string title = "Prompt execution failed";
        using (var main = new Form1("guest", false, false))
        {
            main.CreateControl();
            IntPtr handle = main.Handle;
            var exception = FixtureError();
            var showException = typeof(Form1).GetMethod("ShowException", BindingFlags.Instance | BindingFlags.NonPublic);
            WithDialog(() =>
            {
                var task = Task.Run(() => showException.Invoke(main, new object[] { title, exception, "RunPromptAsync", "CommonActionService.cs", 123 }));
                while (!task.IsCompleted) { Application.DoEvents(); System.Threading.Thread.Sleep(5); }
                task.GetAwaiter().GetResult();
            }, (dialog, log) =>
            {
                check(log.Multiline && log.ReadOnly && log.Visible && log.Height > 70, "Visible selectable log");
                check(log.Text.Contains(title) && log.Text.Contains("Fixture error") && log.Text.Contains("fixture cause"),
                    "Worker-thread error includes the cause");
                check(log.Text.Contains("InvalidOperationException") && log.Text.Contains("ArgumentException") &&
                    !log.Text.Contains("hidden-value"), "Diagnostic exception chain masks credentials");
                check(log.Text.Contains("CommonActionService.cs:123 (RunPromptAsync)") && log.Text.Contains("FixtureError"),
                    "Calling operation and exception stack are present");
                check(log.Text.Contains("Forbidden") && !log.Text.Contains("private-report"), "OCR status without response body");
                log.SelectAll();
                check(log.SelectedText == log.Text, "Whole diagnostic is selectable");
                check(Controls(dialog).OfType<Button>().Any(button => button.Text == "로그 복사" &&
                    button.DialogResult == DialogResult.None && button.Visible), "Copy is separate from closing");
                dialog.AcceptButton.PerformClick();
            });

            string longText = new string('가', 36000) + " end-of-details";
            WithDialog(() => main.ShowError(title, longText), (dialog, log) =>
            {
                check(log.Text.EndsWith(" end-of-details") && !log.Text.Contains("fixture cause"),
                    "Long details survive and previous failure is absent");
                dialog.CancelButton.PerformClick();
            });
        }

        var box = typeof(Form1).Assembly.GetType("LMReplacer.DiagnosticMessageBox").GetMethod("Show");
        using (var owner = new Form())
        {
            owner.Show();
            foreach (DialogResult expected in new[] { DialogResult.Yes, DialogResult.No, DialogResult.Cancel, DialogResult.OK })
            {
                DialogResult result = DialogResult.None;
                var buttons = expected == DialogResult.OK ? MessageBoxButtons.OK : MessageBoxButtons.YesNo;
                WithDialog(() => result = (DialogResult)box.Invoke(null, new object[]
                {
                    "테스트 메시지", "확인", buttons, MessageBoxIcon.Question, owner, null, null,
                    "Fixture", @"C:\private\Fixture.cs", 42
                }), (dialog, log) =>
                {
                    check(dialog.Owner == owner && log.Text.Contains("Fixture.cs:42") && !log.Text.Contains("private"),
                        "Owned dialog records only the source file name");
                    if (expected == DialogResult.Cancel) dialog.Close();
                    else if (expected == DialogResult.No) dialog.CancelButton.PerformClick();
                    else dialog.AcceptButton.PerformClick();
                });
                check(result == (expected == DialogResult.Cancel ? DialogResult.No : expected), "Modal choice " + expected);
            }
        }
    }
}
