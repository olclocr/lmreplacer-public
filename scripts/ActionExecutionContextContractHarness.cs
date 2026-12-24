using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class ActionExecutionContextContractHarness
{
    private static readonly Assembly App=typeof(PromptItem).Assembly;
    private static readonly Type ContextType=App.GetType("LMReplacer.ActionExecutionContext");
    private static readonly Type Common=App.GetType("LMReplacer.CommonActionService"),Helper=App.GetType("LMReplacer.PromptExecutionContextHelpers");
    private static readonly JArray Captures=new JArray();
    private static int checks;
    private static void Check(bool value,string message) { if(!value) throw new Exception(message); checks++; }
    private static object Call(Type owner,string name,params object[] args)
    {
        try { return owner.GetMethod(name,BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic).Invoke(null,args); }
        catch(TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static object Context(string selected="",string full="",string text="",string speech="",bool hasSelection=false,IDictionary<string,string> overlays=null)
    {
        object value=Activator.CreateInstance(ContextType,true);
        foreach(var pair in new Dictionary<string,object> { ["SelectedText"]=selected,["FullText"]=full,["TextParameter"]=text,["SpeechText"]=speech,["HasSelectedText"]=hasSelection,["OverlayTexts"]=overlays }) ContextType.GetProperty(pair.Key).SetValue(value,pair.Value);
        return value;
    }
    private static PromptItem Prompt(string body,params string[] arguments) => new PromptItem { Prompt=body,Arguments=arguments==null?null:arguments.ToList() };
    private static IDictionary<string,string> Values(string json) => JObject.Parse(json).Properties().ToDictionary(property=>property.Name,property=>(string)property.Value,StringComparer.Ordinal);
    private static JToken Canonical(IDictionary<string,string> values)
    {
        if(values==null) return JValue.CreateNull();
        var result=new JObject(); foreach(var pair in values.OrderBy(pair=>pair.Key,StringComparer.Ordinal)) result[pair.Key]=pair.Value==null?JValue.CreateNull():new JValue(pair.Value); return result;
    }
    private static void Arguments(string name,object context,string expectedHelper,string expectedCommon)
    {
        string before=JsonConvert.SerializeObject(context);
        var panel=(IDictionary<string,string>)Call(Helper,"BuildPresetArguments",context);
        var common=(IDictionary<string,string>)Call(Common,"BuildPresetArguments",context);
        Check(JToken.DeepEquals(Canonical(panel),JToken.Parse(expectedHelper)),"panel raw argument output: "+name);
        Check(JToken.DeepEquals(Canonical(common),JToken.Parse(expectedCommon)),"common raw argument/speech output: "+name);
        Check(before==JsonConvert.SerializeObject(context),"argument projection preserves source: "+name);
        Captures.Add(new JObject { ["case"]="arguments-"+name,["panel"]=Canonical(panel),["common"]=Canonical(common) });
        if(context==null) return;
        var again=(IDictionary<string,string>)Call(Common,"BuildPresetArguments",context);
        Check(!ReferenceEquals(panel,common) && !ReferenceEquals(common,again),"repeated projections create independent dictionaries: "+name);
        panel["fixture mutation"]="panel only"; common["another mutation"]="common only";
        Check(!again.ContainsKey("fixture mutation") && !again.ContainsKey("another mutation") && before==JsonConvert.SerializeObject(context),"returned dictionary mutation does not escape: "+name);
        common["CASE PROBE"]="first"; common["case probe"]="second";
        Check(common["CASE PROBE"]=="second" && common.Keys.Count(key=>string.Equals(key,"case probe",StringComparison.OrdinalIgnoreCase))==1,"destination dictionary remains case insensitive: "+name);
    }
    private static void Validation(string name,PromptItem prompt,object context,bool requireSelection,string expectedCommon,string expectedPanel)
    {
        string source=JsonConvert.SerializeObject(prompt),input=JsonConvert.SerializeObject(context);
        string common=(string)Call(Common,"GetPromptInputValidationMessage",context,requireSelection,prompt);
        string panel=(string)Call(Helper,"GetValidationMessage",prompt,context,"fixture missing text");
        Check(common==expectedCommon,"common validation precedence: "+name+" actual="+common);
        Check(panel==expectedPanel,"panel validation precedence: "+name+" actual="+panel);
        Check(source==JsonConvert.SerializeObject(prompt) && input==JsonConvert.SerializeObject(context),"validation leaves prompt/context unchanged: "+name);
        Captures.Add(new JObject { ["case"]="validation-"+name,["common"]=common==null?JValue.CreateNull():new JValue(common),["panel"]=panel==null?JValue.CreateNull():new JValue(panel) });
    }
    private static void Dispatch(string name,object context,string expected)
    {
        string before=JsonConvert.SerializeObject(context),actual=(string)Call(Common,"GetPromptDispatchText",context);
        Check(actual==expected && before==JsonConvert.SerializeObject(context),"raw dispatch selection/full-text fallback: "+name);
        Captures.Add(new JObject { ["case"]="dispatch-"+name,["text"]=actual });
    }
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root=Path.GetFullPath(args[0]).TrimEnd('\\')+"\\",sandbox=Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
            Check(root.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("action-context-") && string.Equals(root,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase),"actual assembly/config stay in owned GUID fixture");
            Arguments("null",null,"null","null");
            Arguments("empty",Context(),"{}","{}");
            Arguments("null-speech",Context(speech:null,overlays:Values("{\"speech\":\"overlay speech\",\"red\":null}")),"{\"speech\":\"overlay speech\",\"red\":null}","{\"speech\":\"overlay speech\",\"red\":null}");
            Arguments("empty-speech",Context(speech:"",overlays:Values("{\"speech\":\"overlay speech\"}")),"{\"speech\":\"overlay speech\"}","{\"speech\":\"overlay speech\"}");
            Arguments("blank-speech",Context(speech:" \r\n",overlays:Values("{\"SPEECH\":\"overlay speech\",\"red\":\"  raw red  \"}")),"{\"SPEECH\":\"overlay speech\",\"red\":\"  raw red  \"}","{\"SPEECH\":\" \\r\\n\",\"red\":\"  raw red  \"}");
            Arguments("speech-only",Context(speech:"음성 {text}\nraw"),"{}","{\"speech\":\"음성 {text}\\nraw\"}");
            Arguments("case-collision",Context(speech:"actual speech",overlays:Values("{\"RED\":\"first\",\"red\":\"last\",\"SPEECH\":null}")),"{\"RED\":\"last\",\"SPEECH\":null}","{\"RED\":\"last\",\"SPEECH\":\"actual speech\"}");
            Arguments("read-only",Context(overlays:new ReadOnlyDictionary<string,string>(Values("{\"blue\":\"raw blue\",\"green\":null,\"\":\"empty key\"}"))),"{\"blue\":\"raw blue\",\"green\":null,\"\":\"empty key\"}","{\"blue\":\"raw blue\",\"green\":null,\"\":\"empty key\"}");
            string select="Select text first.",missing="fixture missing text",speech="There is no speech transcript to process.",red="Capture red overlay text first.",green="Capture green overlay text first.";
            Validation("no-prompt",null,null,true,select,"No prompt was selected.");
            Validation("no-context",Prompt(""),null,false,select,"There is no text to process.");
            Validation("no-placeholder",Prompt("plain"),Context(),true,"","");
            Validation("text-empty",Prompt("{text}"),Context(),false,select,missing);
            Validation("text-panel-only",Prompt("{text}"),Context(text:"transcript"),false,select,"");
            Validation("text-common-only",Prompt("{text}"),Context(selected:"selection",hasSelection:true),true,"",missing);
            Validation("text-not-explicit",Prompt("{ TeXt }"),Context(selected:"selection",text:"transcript"),true,select,"");
            Validation("text-nonexplicit-allowed",Prompt("{text}"),Context(selected:"selection",text:"transcript"),false,"","");
            Validation("text-whitespace",Prompt("{text}"),Context(selected:" \r\n",text:" \t",hasSelection:true),false,select,missing);
            Validation("argument-text",Prompt("plain"," TEXT "),Context(selected:"selection",text:"transcript",hasSelection:true),true,"","");
            Validation("argument-speech",Prompt("plain"," speech "),Context(),false,speech,"");
            Validation("speech-whitespace",Prompt("{SpEeCh}"),Context(speech:" \n"),false,speech,"");
            Validation("speech-ready",Prompt("{speech}"),Context(speech:"raw transcript"),false,"","");
            Validation("text-before-speech",Prompt("{text} {speech} {red}"),Context(),true,select,missing);
            Validation("speech-before-overlay",Prompt("{speech} {red}"),Context(),false,speech,red);
            Validation("overlay-before-green",Prompt("{blue} {green} {red}"),Context(),false,red,red);
            Validation("overlay-green-missing",Prompt("{blue} {green} {red}"),Context(overlays:Values("{\"red\":\"r\"}")),false,green,green);
            Validation("overlay-whitespace",Prompt("{red}"),Context(overlays:Values("{\"red\":\" \"}")),false,red,red);
            Validation("overlay-case-sensitive",Prompt("{red}"),Context(overlays:Values("{\"RED\":\"r\"}")),false,red,red);
            Validation("overlay-case-insensitive",Prompt("{red}"),Context(overlays:new Dictionary<string,string>(StringComparer.OrdinalIgnoreCase) { ["RED"]=" raw " }),false,"","");
            Validation("argument-overlay",Prompt("plain"," Blue "),Context(overlays:Values("{\"blue\":\"b\"}")),false,"","");
            Dispatch("null",null,""); Dispatch("empty",Context(),""); Dispatch("null-fields",Context(selected:null,full:null),"");
            Dispatch("selected",Context(selected:" selected \n",full:"full",text:"different parameter")," selected \n");
            Dispatch("full",Context(selected:" \r\n",full:" full \n",text:"different parameter")," full \n");
            Dispatch("raw-full-whitespace",Context(selected:null,full:" \t")," \t");
            using(var hash=SHA256.Create()) Console.WriteLine("Action context SHA256="+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Captures.ToString(Formatting.None)))).Replace("-","").ToLowerInvariant());
            Console.WriteLine("Action context passed: "+checks+" actual argument/validation/dispatch checks; "+Captures.Count+" cases; no capture, window, clipboard, audio, network or process action."); return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
