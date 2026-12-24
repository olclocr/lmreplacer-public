using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using System.Windows.Forms;
using LMReplacer;
using Newtonsoft.Json.Linq;

internal static class PostActionShortcutContractHarness
{
    private static int checks, combinations;
    private const BindingFlags All = BindingFlags.Instance | BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic;
    private static readonly StringBuilder Captures = new StringBuilder();
    private static void Check(bool value, string message) { if (!value) throw new Exception(message); checks++; }
    private static object Call(object target, string name, params object[] args)
    {
        try { return target.GetType().GetMethod(name, All).Invoke(target, args); }
        catch (TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static string Convert(Keys key, uint modifiers) => (string)typeof(Form1).GetMethod("BuildSendKeysShortcut", All).Invoke(null, new object[] { key, modifiers });
    private static string Display(Keys key, uint modifiers) => (string)typeof(Form1).GetMethod("FormatPostActionShortcut", All).Invoke(null, new object[] { key, modifiers });
    private static Dictionary<Keys, string> Tokens()
    {
        var tokens = new Dictionary<Keys, string>();
        for (int i = 0; i < 26; i++) tokens[(Keys)(65+i)] = ((char)('a'+i)).ToString();
        for (int i = 0; i < 10; i++) { tokens[(Keys)(48+i)] = i.ToString(); tokens[(Keys)(96+i)] = "{NUMPAD"+i+"}"; }
        for (int i = 1; i <= 24; i++) tokens[(Keys)(111+i)] = "{F"+i+"}";
        var keys = new[] { Keys.Back,Keys.Tab,Keys.Enter,Keys.Escape,Keys.Space,Keys.PageUp,Keys.PageDown,Keys.End,Keys.Home,Keys.Left,Keys.Up,Keys.Right,Keys.Down,Keys.Insert,Keys.Delete,Keys.Oemcomma,Keys.OemPeriod,Keys.OemMinus,Keys.Oemplus };
        var values = new[] { "{BACKSPACE}","{TAB}","{ENTER}","{ESC}"," ","{PGUP}","{PGDN}","{END}","{HOME}","{LEFT}","{UP}","{RIGHT}","{DOWN}","{INSERT}","{DELETE}",",",".","-","=" };
        for (int i = 0; i < keys.Length; i++) tokens[keys[i]] = values[i];
        return tokens;
    }
    private static void Matrix()
    {
        int[] extras = { -1,int.MinValue,int.MaxValue,(int)Keys.KeyCode,(int)Keys.Modifiers,(int)Keys.Shift,(int)Keys.Control,(int)Keys.Alt,(int)(Keys.Control|Keys.C),(int)(Keys.Shift|Keys.F1),256,65536 };
        var keys = Enumerable.Range(0,256).Concat(extras).Concat(Enum.GetValues(typeof(Keys)).Cast<Keys>().Select(key=>(int)key)).Distinct().ToArray();
        var modifiers = Enumerable.Range(0,32).Select(value=>(uint)value).Concat(new uint[] { 0x4002,0x80000008,uint.MaxValue }).ToArray();
        var original = CultureInfo.CurrentCulture;
        try
        {
            foreach (string culture in new[] { "en-US","tr-TR","ar-SA" })
            {
                CultureInfo.CurrentCulture = CultureInfo.GetCultureInfo(culture);
                var tokens = Tokens();
                foreach (int value in keys)
                foreach (uint flags in modifiers)
                {
                    var key = (Keys)value; string token;
                    string prefix = ((flags&2)!=0?"^":"")+((flags&4)!=0?"+":"")+((flags&1)!=0?"%":"");
                    string expected = tokens.TryGetValue(key,out token) ? prefix+token : null;
                    string display = key==Keys.None ? "None" : ((flags&2)!=0?"Ctrl + ":"")+((flags&4)!=0?"Shift + ":"")+((flags&1)!=0?"Alt + ":"")+key;
                    string actual = Convert(key,flags), actualDisplay = Display(key,flags);
                    if (actual!=expected || actualDisplay!=display) throw new Exception("shortcut output mismatch: "+culture+"/"+value+"/"+flags);
                    Check(FollowingActionExecutionPlan.FormatShortcut(key,flags)==(key==Keys.None?"단축키 없음":display),"shared formatting with preserved no-key label");
                    Captures.Append(culture).Append('|').Append(value.ToString(CultureInfo.InvariantCulture)).Append('|').Append(flags.ToString(CultureInfo.InvariantCulture)).Append('|').Append(actual??"<null>").Append('|').Append(actualDisplay).Append('\n');
                    combinations++;
                }
            }
        }
        finally { CultureInfo.CurrentCulture = original; }
        Check(Convert(Keys.A,8)=="a" && Convert(Keys.A,0)=="a" && Convert(Keys.A,uint.MaxValue)=="^+%a","Windows and unknown modifier bits remain ignored");
        Check(Convert(Keys.Control|Keys.C,2)==null && Display(Keys.Control|Keys.C,2)=="Ctrl + C, Control","embedded key flags remain unmasked");
        Check(Convert(Keys.None,uint.MaxValue)==null && Display(Keys.None,uint.MaxValue)=="None","no-key diagnostic label remains distinct");
        Check(Convert(Keys.Return,0)=="{ENTER}" && Convert(Keys.Prior,0)=="{PGUP}" && Convert(Keys.Next,0)=="{PGDN}","key aliases retain encoding");
        Check(Convert(Keys.OemQuotes,0)==null && Convert(Keys.Divide,0)==null && Convert(Keys.LWin,0)==null,"unsupported keys remain unsupported");
        for(int i=0;i<4;i++) Check(Convert(Keys.A,7)=="^+%a" && Display(Keys.A,7)=="Ctrl + Shift + Alt + A","repeated conversion remains stateless");
    }
    private static async Task EarlyBoundaries()
    {
        // Only paths that finish before any foreground-window or SendKeys API are invoked.
        var form = (Form1)FormatterServices.GetUninitializedObject(typeof(Form1));
        Func<Keys,uint,decimal,object,Task<bool>> perform = (key,flags,delay,session) => (Task<bool>)Call(form,"PerformPostActionShortcutAsync",key,flags,delay,"fixture",IntPtr.Zero,IntPtr.Zero,session);
        Check(!await perform(Keys.None,uint.MaxValue,decimal.MaxValue,null),"no key skips action before scheduling");
        Check(!await perform(Keys.OemQuotes,2,0m,null),"unsupported key skips action before focus");
        var type=typeof(ServerSettings).Assembly.GetType("LMReplacer.PromptExecutionSession");
        var reason=Enum.Parse(typeof(ServerSettings).Assembly.GetType("LMReplacer.PromptExecutionCancellationReason"),"PopupClosed");
        object session=Activator.CreateInstance(type,true); Call(session,"Cancel",reason);
        var token=(CancellationToken)type.GetProperty("CancellationToken").GetValue(session);
        try { await perform(Keys.Enter,2,decimal.MinValue,session); throw new Exception("pre-cancellation was ignored"); }
        catch(OperationCanceledException ex) { Check(ex.CancellationToken==token,"pre-cancellation keeps original token before focus"); }
        object delayed=Activator.CreateInstance(type,true); var timer=Stopwatch.StartNew();
        Task<bool> pending=perform(Keys.Enter,2,decimal.MaxValue,delayed);
        await Task.Delay(60); Check(!pending.IsCompleted,"clamped upper delay does not send immediately"); Call(delayed,"Cancel",reason);
        if(await Task.WhenAny(pending,Task.Delay(2000))!=pending) throw new TimeoutException("delayed shortcut cancellation did not finish");
        try { await pending; throw new Exception("delayed cancellation was ignored"); }
        catch(OperationCanceledException ex) { Check(ex.CancellationToken==(CancellationToken)type.GetProperty("CancellationToken").GetValue(delayed),"delayed cancellation keeps original token"); }
        Check(timer.Elapsed<TimeSpan.FromSeconds(2),"cancellation finishes before full delay");
        for(int i=0;i<2;i++)
        {
            try { await perform(Keys.Enter,0,-1m,null); throw new Exception("missing target failure hidden"); }
            catch(InvalidOperationException ex) { Check(ex.Message=="No paste target was captured. Paste was canceled.","missing target exact failure before native APIs"); }
        }
        Check(!await perform(Keys.None,0,0m,null),"early no-action path recovers after target failure");
    }
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify(); string root=Path.GetFullPath(args[0]).TrimEnd('\\')+"\\",sandbox=Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
            Check(root.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("post-shortcut-") && string.Equals(root,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase),"isolated GUID fixture root");
            string path=Path.Combine(root,"default_settings.local.json"); var defaults=JObject.Parse(File.ReadAllText(path)); defaults["bootstrap_webhub_url"]=""; defaults["server_settings"]["prompt_hub_url"]=""; File.WriteAllText(path,defaults.ToString());
            SettingsService.Instance.SaveServerSettings(new ServerSettings { LogPayloads=false,PromptHubUrl="",ApiKey=null,OcrApiKey=null });
            Matrix(); Task.Run(EarlyBoundaries).GetAwaiter().GetResult();
            using(var hash=SHA256.Create()) Console.WriteLine("Post-action shortcut SHA256="+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Captures.ToString()))).Replace("-","").ToLowerInvariant());
            Console.WriteLine("Post-action shortcuts passed: "+checks+" checks; "+combinations+" key/modifier/culture cases; no physical keys, windows, clipboard or network.");
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
