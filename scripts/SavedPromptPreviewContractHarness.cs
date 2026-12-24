using System;
using System.Collections.Generic;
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

internal static class SavedPromptPreviewContractHarness
{
    private const BindingFlags All=BindingFlags.Instance|BindingFlags.Static|BindingFlags.Public|BindingFlags.NonPublic;
    private static readonly Guid Target=Guid.Parse("11111111-1111-1111-1111-111111111111");
    private static readonly Guid Other=Guid.Parse("22222222-2222-2222-2222-222222222222");
    private static readonly JArray Captures=new JArray();
    private static SettingsService service;
    private static SettingForm form;
    private static string root;
    private static int checks;
    private static void Check(bool value,string message) { if(!value) throw new Exception(message); checks++; }
    private static PromptItem Prompt(Guid id,string title) => new PromptItem { Id=id,Title=title,Prompt="body "+title,CreatedDate=new DateTime(2020,1,2,3,4,5,DateTimeKind.Utc),FollowingActionPresets=new List<FollowingActionPreset>{new FollowingActionPreset { Id=Guid.Parse("33333333-3333-3333-3333-333333333333"),Name="preset "+title,Description="criteria "+title,ActionType=PromptActionType.AppendNewline }} };
    private static void Current(PromptItem prompt) => typeof(SettingForm).GetField("_currentItem",All).SetValue(form,prompt);
    private static string Json(params PromptItem[] prompts) => JsonConvert.SerializeObject(prompts,Formatting.Indented);
    private static PromptItem Read()
    {
        try { return (PromptItem)typeof(SettingForm).GetMethod("LoadSavedCurrentPromptForPreview",All).Invoke(form,null); }
        catch(TargetInvocationException ex) { throw ex.InnerException; }
    }
    private static string Log()
    {
        if(!File.Exists(SettingsService.LogFilePath)) return "";
        using(var file=new FileStream(SettingsService.LogFilePath,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var reader=new StreamReader(file)) return reader.ReadToEnd();
    }
    private static void Barrier()
    {
        string marker="preview-fixture-"+Guid.NewGuid().ToString("N"); LoggingService.AppendToLog("Preview Fixture Barrier",marker);
        DateTime deadline=DateTime.UtcNow.AddSeconds(4);
        while(DateTime.UtcNow<deadline) { if(Log().Contains(marker)) { checks++; return; } Thread.Sleep(10); }
        throw new TimeoutException("actual preview logger did not reach fixture barrier");
    }
    private static int Errors() => Log().Split(new[]{"Following Action Prompt Preview Load Error"},StringSplitOptions.None).Length-1;
    private static PromptItem Reset(bool warm=true)
    {
        foreach(string file in Directory.GetFiles(root,"prompts.json*")) File.Delete(file);
        File.WriteAllText(SettingsService.PromptsFilePath,Json(Prompt(Target,"cache source")),Encoding.UTF8);
        service.InvalidateCache(); var cached=service.LoadPrompts()[0]; cached.Title="cached unsaved";
        if(!warm) service.InvalidateCache();
        Current(Prompt(Target,"UI unsaved"));
        return cached;
    }
    private static void Capture(string name,PromptItem value)
    {
        string preview=value==null?null:(string)typeof(ServerSettings).Assembly.GetType("LMReplacer.PromptExecutionService").GetMethod("BuildFollowingActionSelectionPreviewPrompt",All).Invoke(null,new object[]{value,"fixture selected","fixture result"});
        if(value!=null) Check(preview.Contains(value.Title) && preview.Contains("criteria ") && preview.Contains("fixture selected"),"actual following-action preview uses retrieved object");
        Captures.Add(new JObject { ["case"]=name,["value"]=value==null?JValue.CreateNull():JObject.FromObject(value),["preview"]=preview==null?JValue.CreateNull():new JValue(preview) });
    }
    private static void WarmCase(string name,string json,string title,bool diagnostic)
    {
        PromptItem cache=Reset(); File.WriteAllText(SettingsService.PromptsFilePath,json,Encoding.UTF8); byte[] bytes=File.ReadAllBytes(SettingsService.PromptsFilePath); int before=Errors();
        PromptItem result=Read(); Barrier();
        Check(result!=null && result.Title==title,name+" result"); Check(ReferenceEquals(result,cache)==(title=="cached unsaved"),"disk result is separate; fallback retains actual cache identity");
        Check(bytes.SequenceEqual(File.ReadAllBytes(SettingsService.PromptsFilePath)),"warm preview never changes source bytes");
        Check(Directory.GetFiles(root,"prompts.json*.bak").Length==0,"warm preview creates no recovery/migration backup");
        Check((Errors()>before)==diagnostic,name+" actual error visibility");
        Capture(name,result);
    }
    private static void Cases()
    {
        Reset(); Current(null); byte[] original=File.ReadAllBytes(SettingsService.PromptsFilePath); Check(Read()==null,"null current selection returns null"); Check(original.SequenceEqual(File.ReadAllBytes(SettingsService.PromptsFilePath)),"null selection does not write"); Capture("null current",null);
        WarmCase("disk before cache",Json(Prompt(Target,"persisted external")),"persisted external",false);
        WarmCase("first duplicate id",Json(Prompt(Other,"other"),Prompt(Target,"first saved"),Prompt(Target,"second saved")),"first saved",false);
        WarmCase("missing target uses cache",Json(Prompt(Other,"other")),"cached unsaved",false);
        WarmCase("empty list uses cache","[]","cached unsaved",false);
        WarmCase("null root uses cache without preview error","null","cached unsaved",false);
        WarmCase("object root error","{}","cached unsaved",true);
        WarmCase("malformed source error","{ malformed","cached unsaved",true);
        WarmCase("leading null element error",Json(null,Prompt(Target,"after null")),"cached unsaved",true);
        WarmCase("trailing null element not reached",Json(Prompt(Target,"before null"),null),"before null",false);
        var zero=Reset(); Current(Prompt(Guid.Empty,"UI empty id")); File.WriteAllText(SettingsService.PromptsFilePath,Json(Prompt(Guid.Empty,"saved empty id")),Encoding.UTF8); var result=Read(); Check(result.Id==Guid.Empty && result.Title=="saved empty id","empty Guid remains a valid equality match"); Capture("empty Guid",result);
        PromptItem cache=Reset(); File.Delete(SettingsService.PromptsFilePath); result=Read(); Check(ReferenceEquals(cache,result) && !File.Exists(SettingsService.PromptsFilePath),"missing source with warm cache does not recreate file"); Capture("missing source warm",result);
        Reset(false); File.Delete(SettingsService.PromptsFilePath); result=Read(); Check(result==null && File.Exists(SettingsService.PromptsFilePath),"cold missing source invokes actual default creation/save"); Check(service.LoadPrompts().Count>0,"default fallback has actual prompts"); Capture("missing source cold",result);
        cache=Reset(); original=File.ReadAllBytes(SettingsService.PromptsFilePath); int errors=Errors();
        using(var held=new FileStream(SettingsService.PromptsFilePath,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) { result=Read(); Check(ReferenceEquals(cache,result),"locked warm source falls back to cache"); }
        Barrier(); Check(Errors()>errors && original.SequenceEqual(File.ReadAllBytes(SettingsService.PromptsFilePath)),"lock failure is logged without mutation"); Capture("warm locked",result);
        result=Read(); Check(result.Title=="cache source" && !ReferenceEquals(result,cache),"direct saved read recovers after releasing lock"); Capture("lock recovery",result);
        Reset(false); original=File.ReadAllBytes(SettingsService.PromptsFilePath);
        using(var held=new FileStream(SettingsService.PromptsFilePath,FileMode.Open,FileAccess.ReadWrite,FileShare.None)) { result=Read(); Check(result==null,"locked cold source retains empty failed-load result"); }
        Check(original.SequenceEqual(File.ReadAllBytes(SettingsService.PromptsFilePath)) && Directory.GetFiles(root,"prompts.json.load-failed-*.bak").Length==0,"blocked quarantine leaves exact source and no backup");
        result=Read(); Check(result.Title=="cache source","direct read can recover before service failure gate clears");
        try { service.SavePrompts(new List<PromptItem>{Prompt(Target,"must refuse")}); throw new Exception("failed-load save gate unexpectedly cleared by direct preview"); }
        catch(IOException) { checks++; }
        service.InvalidateCache(); service.LoadPrompts(); service.SavePrompts(new List<PromptItem>{Prompt(Target,"repaired")}); Check(Read().Title=="repaired","real reload clears gate and save recovers"); Capture("cold lock service recovery",Read());
        foreach(string bad in new[]{"null","{ malformed"})
        {
            Reset(false); File.WriteAllText(SettingsService.PromptsFilePath,bad,Encoding.UTF8); original=File.ReadAllBytes(SettingsService.PromptsFilePath); result=Read();
            string[] backups=Directory.GetFiles(root,"prompts.json.load-failed-*.bak");
            Check(result==null && !File.Exists(SettingsService.PromptsFilePath) && backups.Length==1,"cold failure invokes actual service quarantine"); Check(original.SequenceEqual(File.ReadAllBytes(backups[0])),"quarantine preserves exact bytes");
            Check(Read()==null && !File.Exists(SettingsService.PromptsFilePath),"failed cached-empty result remains stable without recreating source"); Capture("cold quarantine "+bad,result);
        }
        Reset(false); var legacy=JObject.FromObject(Prompt(Target,"legacy direct")); legacy["Description"]="legacy raw"; legacy["InputDescriptions"]=new JArray(new JObject{["InputType"]="text",["Description"]="fixture rule"});
        string raw=new JArray(legacy).ToString(); File.WriteAllText(SettingsService.PromptsFilePath,raw,Encoding.UTF8); original=File.ReadAllBytes(SettingsService.PromptsFilePath);
        result=Read(); Check(result.Description=="legacy raw" && original.SequenceEqual(File.ReadAllBytes(SettingsService.PromptsFilePath)),"matching direct preview bypasses migration as before"); Check(!File.Exists(SettingsService.PromptsFilePath+".before-yaml-autoprompt-migration.bak"),"direct match does not create migration backup"); Capture("legacy direct",result);
        Current(Prompt(Other,"missing current")); result=Read(); string backup=SettingsService.PromptsFilePath+".before-yaml-autoprompt-migration.bak";
        Check(result==null && File.Exists(backup) && original.SequenceEqual(File.ReadAllBytes(backup)),"nonmatching cold fallback performs actual migration with exact backup"); Check(service.LoadPrompts()[0].Description=="Description of input:\n  allof:\n    - \"{text} fixture rule\"","fallback migration policy unchanged"); Capture("legacy fallback migration",result);
        Reset(false); File.WriteAllText(SettingsService.PromptsFilePath,Json(null,Prompt(Target,"after null")),Encoding.UTF8);
        try { Read(); throw new Exception("cold null-element fallback failure hidden"); } catch(NullReferenceException) { checks++; }
        File.WriteAllText(SettingsService.PromptsFilePath,Json(Prompt(Target,"after failure")),Encoding.UTF8); result=Read(); Check(result.Title=="after failure","read recovers after terminal null-element failure"); Capture("terminal failure recovery",result);
        Barrier();
    }
    [STAThread]
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify(); root=Path.GetFullPath(args[0]).TrimEnd('\\')+"\\"; string sandbox=Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
            Check(root.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) && Path.GetFileName(args[0]).StartsWith("saved-preview-") && string.Equals(root,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase),"isolated GUID preview root");
            string path=Path.Combine(root,"default_settings.local.json"); var defaults=JObject.Parse(File.ReadAllText(path)); defaults["bootstrap_webhub_url"]=""; defaults["server_settings"]["prompt_hub_url"]=""; File.WriteAllText(path,defaults.ToString());
            service=SettingsService.Instance; Check(string.Equals(SettingsService.AppFolderPath.TrimEnd('\\')+"\\",root,StringComparison.OrdinalIgnoreCase),"actual settings IO stays in fixture");
            service.SaveServerSettings(new ServerSettings { LogPayloads=true,PromptHubUrl="",ApiKey=null,OcrApiKey=null });
            form=(SettingForm)FormatterServices.GetUninitializedObject(typeof(SettingForm)); typeof(SettingForm).GetField("_service",All).SetValue(form,service);
            LoggingService.StartLogger(); try { Cases(); } finally { LoggingService.StopLogger(); }
            using(var hash=SHA256.Create()) Console.WriteLine("Saved preview SHA256="+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(Captures.ToString(Formatting.None)))).Replace("-","").ToLowerInvariant());
            Console.WriteLine("Saved preview passed: "+checks+" actual filesystem/cache/preview/recovery checks; "+Captures.Count+" captures; no window, native action or network.");
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
