using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class RefinementProjectionContractHarness
{
    private const BindingFlags All = BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Instance | BindingFlags.Static;
    private static int checks;
    private static readonly JArray Captures = new JArray();
    private static void Check(bool value,string message) { if(!value) throw new Exception(message); checks++; }
    private static readonly MethodInfo BuildRequest=typeof(PopupForm).GetMethod("BuildPromptEnhanceRefinementRequest",All);
    private static readonly MethodInfo BuildPrompt=typeof(ServerSettings).Assembly.GetType("LMReplacer.PromptRefinementPromptBuilder").GetMethod("BuildAsync",All);
    private static PromptItem Prompt() => new PromptItem { Title=" prompt title ",Description=" description ",Prompt="current prompt",ToolNone=false,Tools=new List<string>{" prompt ","PROMPT","two",null} };
    private static async Task Case(string name,HistoryItem history,PromptItem prompt,string arguments,string tools,string fallback="control fallback",string expectedCurrent=null,string expectedTitle=null)
    {
        string historyBefore=JsonConvert.SerializeObject(history),promptBefore=JsonConvert.SerializeObject(prompt);
        var popup=(PopupForm)FormatterServices.GetUninitializedObject(typeof(PopupForm));
        var main=(Form1)FormatterServices.GetUninitializedObject(typeof(Form1));
        var settings=(ServerSettings)Activator.CreateInstance(typeof(ServerSettings),All,null,new object[]{false},null); settings.ExtractionRegex="(?s)<fixture>(.*?)</fixture>";
        typeof(Form1).GetField("_currentServerSettings",All).SetValue(main,settings);
        typeof(PopupForm).GetField("_mainForm",All).SetValue(popup,main);
        using(var text=new TextBox { Text=fallback })
        {
            typeof(PopupForm).GetField("txtPromptContent",All).SetValue(popup,text);
            object request;
            try { request=BuildRequest.Invoke(popup,new object[]{history,prompt}); }
            catch(TargetInvocationException ex) { throw ex.InnerException; }
            var fields=JObject.FromObject(request);
            Check((string)fields["Arguments"]==arguments,name+" exact argument projection: "+fields["Arguments"]);
            Check((string)fields["AllowedTools"]==tools,name+" exact allowed-tool projection: "+fields["AllowedTools"]);
            Check((string)fields["ExtractionRegex"]==settings.ExtractionRegex,"UI server extraction regex preserved");
            if(expectedCurrent!=null) Check((string)fields["CurrentPrompt"]==expectedCurrent,"current prompt fallback preserves raw text");
            if(expectedTitle!=null) Check((string)fields["Title"]==expectedTitle,"title fallback preserves raw text");
            string result=await (Task<string>)BuildPrompt.Invoke(null,new object[]{request,SettingsService.Instance,null});
            Check(result.Contains("- Available Arguments: "+arguments+Environment.NewLine) && result.Contains("- Allowed Tools: "+tools+Environment.NewLine),"actual final prompt contains exact projections");
            Check(result.Contains("<fixture>결과</fixture>") && result.Contains("(허브 데이터를 가져올 수 없습니다.)") && result.Contains("FIXTURE GUIDE"),"actual final template uses regex, local guide and explicit offline result");
            Check(JsonConvert.SerializeObject(history)==historyBefore && JsonConvert.SerializeObject(prompt)==promptBefore,"request/final prompt leave input objects unchanged");
            Check(!text.IsHandleCreated,"data-only control read creates no window handle");
            Captures.Add(new JObject { ["case"]=name,["request"]=fields,["prompt"]=result });
        }
    }
    private static HistoryItem HistoryArguments() => new HistoryItem { ArgumentValues=new Dictionary<string,string> { ["text"]="reserved",[" clipboard "]="reserved",["speech"]="reserved",["RAG"]="reserved",[" Key "]="one",["key"]="two",["Second"]="three" } };
    private static async Task Cases()
    {
        await Case("null inputs",null,null,"","None",expectedCurrent:"control fallback",expectedTitle:"");
        await Case("history argument fallback",HistoryArguments(),null,"Key, Second","None");
        var declared=Prompt(); declared.Arguments=new List<string>{" first ","FIRST","text",null,"I","i","İ"}; declared.Prompt="{detected} {FIRST} {text}";
        await Case("declared/detected priority",HistoryArguments(),declared,"first, I, İ, detected","prompt, two");
        var detected=Prompt(); detected.Prompt="{d} {{nested}} {x\nbad} {clipboard}";
        await Case("only valid detected argument",HistoryArguments(),detected,"d","prompt, two");
        var reserved=Prompt(); reserved.Arguments=new List<string>{"text",null,"  ","speech","RAG"};
        await Case("reserved-only falls back",HistoryArguments(),reserved,"Key, Second","prompt, two");
        var legacy=new HistoryItem { ExecutedPrompt_Title=" history title ",ExecutedPrompt_Template=" history template ",ExecutedPrompt_Content="executed content",ArgumentValues=null };
        await Case("history template before content",legacy,null,"","None",expectedCurrent:" history template ",expectedTitle:" history title ");
        legacy.ExecutedPrompt_Template=" \t"; await Case("history content before control",legacy,null,"","None",expectedCurrent:"executed content");
        legacy.ExecutedPrompt_Content=" "; await Case("control fallback raw",legacy,null,"","None"," control raw "," control raw ");
        var blank=Prompt(); blank.Title=" \t"; blank.Description=null; blank.Prompt=" \t";
        await Case("blank prompt uses history",legacy,blank,"","prompt, two","",""," history title ");
        var variants=new[] { (List<string>)null,new List<string>(),new List<string>{null," \t"},new List<string>{" saved ","SAVED","second",null},new List<string>{"None","literal"} };
        string[] normalized={"None","None","None","saved, second","None, literal"};
        for(int index=0;index<variants.Length;index++)
        foreach(bool captured in new[]{false,true})
        foreach(string state in new[]{"allowed","disabled","missing"})
        {
            var history=new HistoryItem { ExecutedPrompt_AllowedTools=variants[index],ExecutedPrompt_ToolPolicyCaptured=captured };
            var prompt=state=="missing"?null:Prompt(); if(prompt!=null) prompt.ToolNone=state=="disabled";
            string expected=captured?normalized[index]:state!="allowed"?"None":index<3?"prompt, two":normalized[index];
            await Case("tool policy "+index+"/"+captured+"/"+state,history,prompt,"",expected);
        }
        await Case("repeat original fallback",HistoryArguments(),null,"Key, Second","None");
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify(); string root=Path.GetFullPath(args[0]).TrimEnd('\\')+"\\",sandbox=Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
            Check(root.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("refinement-projection-") && string.Equals(root,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase),"isolated GUID fixture root");
            string path=Path.Combine(root,"default_settings.local.json"); var defaults=JObject.Parse(File.ReadAllText(path)); defaults["bootstrap_webhub_url"]=""; defaults["server_settings"]["prompt_hub_url"]=""; File.WriteAllText(path,defaults.ToString());
            SettingsService.Instance.SaveServerSettings(new ServerSettings { LogPayloads=false,PromptHubUrl="",ApiKey=null,OcrApiKey=null });
            SettingsService.Instance.SaveTools(new List<ToolItem>());
            File.WriteAllText(Path.Combine(root,"PromptGuide.md"),"FIXTURE GUIDE\r\n"); File.WriteAllText(Path.Combine(root,"ToolGuide.md"),"FIXTURE TOOL GUIDE\r\n");
            foreach(string culture in new[]{"en-US","tr-TR"}) { CultureInfo.CurrentCulture=CultureInfo.GetCultureInfo(culture); Cases().GetAwaiter().GetResult(); }
            using(var hash=SHA256.Create()) Console.WriteLine("Refinement projections SHA256="+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Captures.ToString(Formatting.None)))).Replace("-","").ToLowerInvariant());
            Console.WriteLine("Refinement projections passed: "+checks+" actual popup/request/final-prompt checks; "+Captures.Count+" captures; no clipboard, Hub/model network or visible windows.");
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
