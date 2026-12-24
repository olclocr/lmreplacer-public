using System;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class OptimizationGuideContractHarness
{
    private static int checks;
    private static object form;
    private static MethodInfo method;
    private static string promptPath,toolPath;
    private static readonly JArray Captures=new JArray();
    private static readonly string NL=Environment.NewLine;
    private const string PromptHeader="### [프롬프트 가이드] ###";
    private const string ToolHeader="\n### [도구(Tool) 가이드] ###";
    private const string Failure="Guide content not available.";
    private static void Check(bool value,string message) { if(!value) throw new Exception(message); checks++; }
    private static string Read()
    {
        try { return (string)method.Invoke(form,null); } catch(TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static string Expected(string prompt,string tool) => (prompt==null?"":PromptHeader+NL+prompt+NL)+(tool==null?"":ToolHeader+NL+tool+NL);
    private static void Reset()
    {
        foreach(string path in new[]{promptPath,toolPath}) { if(File.Exists(path)) File.Delete(path); else if(Directory.Exists(path)) Directory.Delete(path,false); }
    }
    private static string Capture(string name,string expected)
    {
        string result=Read(); Check(result==expected,name+" exact guide text: "+JsonConvert.SerializeObject(result));
        Captures.Add(new JObject { ["case"]=name,["content"]=result }); return result;
    }
    private static void FilesUnchanged(byte[] prompt,byte[] tool)
    {
        Check((prompt==null?!File.Exists(promptPath):prompt.SequenceEqual(File.ReadAllBytes(promptPath))) && (tool==null?!File.Exists(toolPath):tool.SequenceEqual(File.ReadAllBytes(toolPath))),"guide source bytes/existence unchanged");
    }
    private static string Log()
    {
        if(!File.Exists(SettingsService.LogFilePath)) return "";
        using(var file=new FileStream(SettingsService.LogFilePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var reader=new StreamReader(file)) return reader.ReadToEnd();
    }
    private static int Errors() => Log().Split(new[]{"Guide Read Error"},StringSplitOptions.None).Length-1;
    private static void Barrier()
    {
        string marker="optimization-guide-"+Guid.NewGuid().ToString("N"); LoggingService.AppendToLog("Guide Fixture Barrier",marker);
        DateTime deadline=DateTime.UtcNow.AddSeconds(4);
        while(DateTime.UtcNow<deadline) { if(Log().Contains(marker)) { checks++; return; } Thread.Sleep(10); }
        throw new TimeoutException("actual guide logger did not reach fixture barrier");
    }
    private static void Cases()
    {
        Reset(); Capture("both missing",""); FilesUnchanged(null,null);
        File.WriteAllText(toolPath,"# tool heading\r\nbody\n",new UTF8Encoding(false)); byte[] tool=File.ReadAllBytes(toolPath);
        Capture("tool only preserves heading and literal LF prefix",Expected(null,"# tool heading\r\nbody\n")); FilesUnchanged(null,tool);
        string source="# one\r\n## two\ninline # three\r# four\n  # five\n```md\n# six\n```\n### seven";
        string shifted="### one\r\n#### two\ninline # three\r# four\n  # five\n```md\n### six\n```\n##### seven";
        File.WriteAllText(promptPath,source,new UTF8Encoding(true)); byte[] prompt=File.ReadAllBytes(promptPath); DateTime modified=File.GetLastWriteTimeUtc(promptPath);
        string full=Expected(shifted,"# tool heading\r\nbody\n");
        Capture("both guides and multiline/fenced heading shifting",full); FilesUnchanged(prompt,tool); Check(modified==File.GetLastWriteTimeUtc(promptPath),"read preserves last-write timestamp");
        File.Delete(toolPath); Capture("prompt only",Expected(shifted,null)); FilesUnchanged(prompt,null);
        Reset(); File.WriteAllText(promptPath,""); File.WriteAllText(toolPath,""); Capture("empty files retain both headers",Expected("",""));
        foreach(var encoding in new Encoding[]{new UTF8Encoding(false),new UTF8Encoding(true),Encoding.Unicode})
        {
            Reset(); File.WriteAllText(promptPath,"# 한글\n\ttext|",encoding); prompt=File.ReadAllBytes(promptPath);
            Capture("BOM handling "+encoding.CodePage+"/"+encoding.GetPreamble().Length,Expected("### 한글\n\ttext|",null)); FilesUnchanged(prompt,null);
        }
        Reset(); File.WriteAllBytes(promptPath,new byte[]{255,35,120}); Capture("UTF8 replacement fallback",Expected("\uFFFD#x",null)); FilesUnchanged(new byte[]{255,35,120},null);
        Reset(); string large=new string('#',10000)+"\n# tail"; File.WriteAllText(promptPath,large); Capture("large heading changes first marker only",Expected(new string('#',10002)+"\n### tail",null));
        Reset(); Directory.CreateDirectory(promptPath); File.WriteAllText(toolPath,"fixture tool"); Capture("directory named prompt guide is skipped",Expected(null,"fixture tool"));
        Reset(); File.WriteAllText(promptPath,"# prompt"); File.WriteAllText(toolPath,"tool"); prompt=File.ReadAllBytes(promptPath); tool=File.ReadAllBytes(toolPath); full=Expected("### prompt","tool");
        using(var held=new FileStream(promptPath,FileMode.Open,FileAccess.Read,FileShare.Read)) Capture("shared reader allowed",full);
        using(var exclusive=new FileStream(promptPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) Capture("prompt lock whole-context failure",Failure);
        Barrier(); Check(Errors()==1,"prompt read failure diagnostic is visible exactly once"); FilesUnchanged(prompt,tool); Capture("prompt lock recovery",full);
        using(var exclusive=new FileStream(toolPath,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) Capture("tool lock discards partial prompt context",Failure);
        Barrier(); Check(Errors()==2,"tool read failure diagnostic is visible exactly once"); FilesUnchanged(prompt,tool); Capture("tool lock recovery",full);
        using(var writer=new FileStream(promptPath,FileMode.Open,FileAccess.ReadWrite,FileShare.ReadWrite)) Capture("existing writer conflicts with legacy read-share mode",Failure);
        Barrier(); Check(Errors()==3,"legacy sharing failure remains visible"); FilesUnchanged(prompt,tool);
        foreach(string path in new[]{promptPath,toolPath}) using(var held=new FileStream(path,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) Check(held.CanWrite,"all file reads release handles");
        for(int i=0;i<3;i++) Capture("repeat "+i,full);
        Reset(); Capture("missing again after recovery",""); Barrier(); Check(Errors()==3,"missing files add no failure diagnostic");
    }
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify(); string root=Path.GetFullPath(args[0]).TrimEnd('\\')+"\\",sandbox=Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
            Check(root.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("optimization-guide-") && string.Equals(root,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase),"all guide IO stays in owned GUID root");
            string path=Path.Combine(root,"default_settings.local.json"); var defaults=JObject.Parse(File.ReadAllText(path)); defaults["bootstrap_webhub_url"]=""; defaults["server_settings"]["prompt_hub_url"]=""; File.WriteAllText(path,defaults.ToString());
            SettingsService.Instance.SaveServerSettings(new ServerSettings { LogPayloads=true,PromptHubUrl="",ApiKey=null,OcrApiKey=null });
            var type=typeof(ServerSettings).Assembly.GetType("LMReplacer.OptimizeLoopForm"); form=FormatterServices.GetUninitializedObject(type); method=type.GetMethod("GetCombinedGuideContent",BindingFlags.Instance|BindingFlags.NonPublic);
            promptPath=Path.Combine(root,"PromptGuide.md"); toolPath=Path.Combine(root,"ToolGuide.md");
            LoggingService.StartLogger(); try { Cases(); } finally { LoggingService.StopLogger(); }
            using(var hash=SHA256.Create()) Console.WriteLine("Optimization guide SHA256="+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Captures.ToString(Formatting.None)))).Replace("-","").ToLowerInvariant());
            Console.WriteLine("Optimization guides passed: "+checks+" actual file/text/log/recovery checks; "+Captures.Count+" captures; no form constructor/controls, model or real guide files.");
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
