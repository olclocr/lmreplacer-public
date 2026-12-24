using System;
using System.IO;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Windows.Forms;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class GuideDocumentContractHarness
{
    private static readonly Type FormType=typeof(PromptItem).Assembly.GetType("LMReplacer.GuideForm");
    private static readonly JArray Captures=new JArray();
    private static string root,promptPath,toolPath;
    private static Form form;
    private static int checks;
    private static void Check(bool value,string message) { if(!value) throw new Exception(message); checks++; }
    private static void Reset()
    {
        foreach(string path in new[]{promptPath,toolPath}) { if(File.Exists(path)) File.Delete(path); else if(Directory.Exists(path)) Directory.Delete(path,false); }
    }
    private static void Load(string name,bool success,string fragment,bool error=false,string lockedPath=null)
    {
        using(var form=(Form)Activator.CreateInstance(FormType))
        {
            var browser=(WebBrowser)FormType.GetField("webBrowser1",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
            int completed=0; var navigations=new List<string>();
            browser.DocumentCompleted+=(sender,e)=>completed++; browser.Navigating+=(sender,e)=>navigations.Add(e.Url.AbsoluteUri);
            var paths=new[]{promptPath,toolPath}; var bytes=paths.Select(path=>path!=lockedPath && File.Exists(path)?File.ReadAllBytes(path):null).ToArray();
            string title="fixture title: "+name; form.Text=title; int before=completed;
            FormType.GetMethod("LoadGuide",BindingFlags.Instance|BindingFlags.NonPublic).Invoke(form,null);
            DateTime deadline=DateTime.UtcNow.AddSeconds(5);
            while((completed==before || browser.ReadyState!=WebBrowserReadyState.Complete) && DateTime.UtcNow<deadline) { Application.DoEvents(); Thread.Sleep(10); }
            Check(completed>before && browser.ReadyState==WebBrowserReadyState.Complete,"bounded actual browser document completion: "+name+"; state="+browser.ReadyState+"; text="+browser.DocumentText);
            string html=browser.DocumentText;
            Check(html.IndexOf(fragment,StringComparison.OrdinalIgnoreCase)>=0,"actual document fragment: "+name+" actual="+html);
            Check(form.Text==(success?"LM Replacer 통합 가이드 (Prompt & Tool)":title),"success-only form title assignment: "+name);
            Check(html.Contains("Error loading guide:")==error,"error visibility: "+name);
            Check(!form.Visible && !browser.Visible && navigations.All(url=>url=="about:blank"),"only hidden native browser and local inert document: "+name);
            if(error) Check(!html.Contains("fixture partial prompt"),"read failure discards partial guide document: "+name);
            for(int index=0;index<paths.Length;index++)
            {
                if(paths[index]==lockedPath) Check(File.Exists(paths[index]),"fixture locked file remains present: "+name);
                else if(bytes[index]==null) Check(!File.Exists(paths[index]),"missing source unchanged: "+name);
                else Check(bytes[index].SequenceEqual(File.ReadAllBytes(paths[index])),"guide source bytes unchanged: "+name);
            }
            Captures.Add(new JObject { ["case"]=name,["html"]=html.Replace(root,"<fixture>\\"),["title"]=form.Text });
        }
    }
    private static void RepeatedLoad()
    {
        Reset();
        using(var form=(Form)Activator.CreateInstance(FormType))
        {
            var browser=(WebBrowser)FormType.GetField("webBrowser1",BindingFlags.Instance|BindingFlags.NonPublic).GetValue(form);
            int completed=0; browser.DocumentCompleted+=(sender,e)=>completed++;
            var method=FormType.GetMethod("LoadGuide",BindingFlags.Instance|BindingFlags.NonPublic); method.Invoke(form,null);
            DateTime deadline=DateTime.UtcNow.AddSeconds(5);
            while((completed==0 || browser.ReadyState!=WebBrowserReadyState.Complete) && DateTime.UtcNow<deadline) { Application.DoEvents(); Thread.Sleep(10); }
            Check(completed>0 && browser.ReadyState==WebBrowserReadyState.Complete,"repeated-call fixture first browser document completes");
            string before=browser.DocumentText; int count=completed;
            File.WriteAllText(promptPath,"# repeated guide",Encoding.UTF8); method.Invoke(form,null);
            deadline=DateTime.UtcNow.AddMilliseconds(200); while(DateTime.UtcNow<deadline) { Application.DoEvents(); Thread.Sleep(10); }
            Check(!browser.AllowNavigation && browser.DocumentText==before && completed==count,"legacy repeated LoadGuide keeps existing document with navigation disabled in observed window");
            Check(form.Text=="LM Replacer 통합 가이드 (Prompt & Tool)" && !form.Visible,"repeated loader still updates success title without showing form");
            Captures.Add(new JObject { ["case"]="repeated-navigation-disabled",["html"]=browser.DocumentText,["title"]=form.Text,["completion_delta"]=completed-count });
        }
    }
    private static void Render(string name,string markdown,string expected,bool nullFailure=false)
    {
        Type service=typeof(PromptItem).Assembly.GetType("LMReplacer.GuideDocumentService");
        MethodInfo method=service==null?FormType.GetMethod("ConvertMarkdownToHtml",BindingFlags.Instance|BindingFlags.NonPublic):service.GetMethod("ConvertMarkdownToHtml",BindingFlags.Static|BindingFlags.NonPublic|BindingFlags.Public);
        string actual=null; Exception failure=null;
        try { actual=(string)method.Invoke(service==null?form:null,new object[]{markdown}); } catch(TargetInvocationException ex) { failure=ex.InnerException; }
        Check(nullFailure?failure is ArgumentNullException:failure==null && actual==expected,"legacy raw renderer: "+name+" actual="+JsonConvert.SerializeObject(actual));
        Captures.Add(new JObject { ["case"]="render-"+name,["html"]=actual==null?JValue.CreateNull():new JValue(actual),["failure"]=failure==null?JValue.CreateNull():new JValue(failure.GetType().Name) });
    }
    private static void Cases()
    {
        Reset(); Load("missing",false,"Guide files not found.");
        File.WriteAllText(promptPath,"",new UTF8Encoding(false)); Load("empty-prompt",true,"<hr");
        Reset(); File.WriteAllText(toolPath,"",new UTF8Encoding(false)); Load("empty-tool",true,"LM Replacer 통합 가이드");
        File.WriteAllText(toolPath,"# tool\nbody",new UTF8Encoding(false)); Load("tool-only",true,"<h1>tool</h1>");
        File.WriteAllText(promptPath,"# prompt\nbody",new UTF8Encoding(true)); Load("both-utf8",true,"<h1>prompt</h1>");
        File.WriteAllText(promptPath,"# 유니코드\n본문",Encoding.Unicode); Load("utf16-bom",true,"유니코드");
        File.WriteAllBytes(promptPath,new byte[]{35,32,255,10,120}); Load("invalid-utf8-replacement",true,"�");
        File.WriteAllText(promptPath,"# heading\r\n> quote\n- list\rraw\n`inline`",new UTF8Encoding(false)); Load("mixed-endings",true,"<blockquote>");
        using(var file=new FileStream(promptPath,FileMode.Open,FileAccess.Read,FileShare.Read)) Load("shared-read",true,"inline");
        byte[] promptBefore=File.ReadAllBytes(promptPath);
        using(var file=new FileStream(promptPath,FileMode.Open,FileAccess.Read,FileShare.None)) Load("prompt-locked",false,"PromptGuide.md",true,promptPath);
        Check(promptBefore.SequenceEqual(File.ReadAllBytes(promptPath)),"locked prompt bytes unchanged after lock release");
        File.WriteAllText(promptPath,"fixture partial prompt",Encoding.UTF8);
        byte[] toolBefore=File.ReadAllBytes(toolPath);
        using(var file=new FileStream(toolPath,FileMode.Open,FileAccess.Read,FileShare.None)) Load("tool-locked-partial",false,"ToolGuide.md",true,toolPath);
        Check(toolBefore.SequenceEqual(File.ReadAllBytes(toolPath)),"locked tool bytes unchanged after lock release");
        Load("recovery",true,"fixture partial prompt");
        foreach(string path in new[]{promptPath,toolPath}) using(var file=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) Check(file.Length>0,"guide reads release file handles");
        Reset(); Directory.CreateDirectory(promptPath); Load("directory-is-missing",false,"Guide files not found."); Reset();
        RepeatedLoad();
        Render("null",null,null,true); Render("empty","",""); Render("h1","# heading\nbody","<h1>heading</h1>body");
        Render("h2-legacy-close","## heading\n","<h2>heading</h1>"); Render("h3","### heading\n","<h3>heading</h3>"); Render("h4","#### heading\n","<h4>heading</h4>");
        Render("text-fence","```text\nx < y\n```\nafter","<pre>x < y</pre>after"); Render("plain-fence","```\nx\n```","<pre>x</pre>");
        Render("typed-fence-quirk","```csharp\nx\n```","<code></code>`csharp<br/>x<br/><code></code>`"); Render("quote","> quoted\nnext","<blockquote>quoted</blockquote><br/>next");
        Render("list","- a\n* b","<li>a</li><br/><li>b</li>"); Render("newlines","a\r\nb\rc\n","a<br/>b\rc<br/>");
        Render("inline","`code`","<code>code</code>"); Render("rule","---\nx","<hr/>x"); Render("raw-html","<b>raw</b>& text","<b>raw</b>& text"); Render("bold","**bold**","<b>bold</b>");
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            root=Path.GetFullPath(args[0]).TrimEnd('\\')+"\\"; string sandbox=Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
            if(!root.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(args[0]).StartsWith("guide-document-") || !string.Equals(root,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase)) throw new Exception("Owned GUID fixture required.");
            promptPath=Path.Combine(root,"PromptGuide.md"); toolPath=Path.Combine(root,"ToolGuide.md");
            using(form=(Form)Activator.CreateInstance(FormType))
            {
                Cases();
                using(var hash=SHA256.Create()) Console.WriteLine("Guide document SHA256="+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Captures.ToString(Formatting.None)))).Replace("-","").ToLowerInvariant());
                Console.WriteLine("Guide document passed: "+checks+" actual hidden native browser/title/file/render checks; "+Captures.Count+" cases; no Show, focus, external navigation or active content.");
            }
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
