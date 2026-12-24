using System;
using System.IO;
using System.Reflection;
using System.Runtime.Serialization;
using System.Security.Cryptography;
using System.Text;
using LMReplacer;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

internal static class OptimizationTagContractHarness
{
    private static int Main(string[] args)
    {
        try
        {
            ContractTestRuntime.Verify();
            string root=Path.GetFullPath(args[0]).TrimEnd('\\')+"\\",sandbox=Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
            if(!root.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) || !Path.GetFileName(args[0]).StartsWith("optimization-tag-") || !string.Equals(root,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase)) throw new Exception("Owned GUID fixture required.");
            var assembly=typeof(ServerSettings).Assembly;
            var formType=assembly.GetType("LMReplacer.OptimizeLoopForm");
            object form=FormatterServices.GetUninitializedObject(formType);
            var optimizer=formType.GetMethod("ExtractTagFromRegex",BindingFlags.NonPublic|BindingFlags.Instance);
            var refinement=assembly.GetType("LMReplacer.PromptRefinementPromptBuilder").GetMethod("ExtractTagFromRegex",BindingFlags.NonPublic|BindingFlags.Public|BindingFlags.Static);
            string[][] cases={new[]{(string)null,"<|FINAL|>"},new[]{"","<|FINAL|>"},new[]{" \r\n","<|FINAL|>"},new[]{"plain","<|FINAL|>"},new[]{"<>","<|FINAL|>"},new[]{"{}","<|FINAL|>"},new[]{"<final>(.*?)</final>","<final>"},new[]{"(?s)<|FINAL|>(.*?)<|/FINAL|>","<|FINAL|>"},new[]{@"\<final\>(.*?)\</final\>","<final>"},new[]{"<a>.*</a>","<a>"},new[]{"RESULT (.*)","RESULT"},new[]{"(?<named>.*?)","<named>"},new[]{"< tag >","<tag>"},new[]{"<한글>","<한글>"},new[]{"</tag>","</tag>"},new[]{"<plain><|pipe|>","<|plain|>"},new[]{"<broken\nline>","<broken\nline>"},new[]{@"prefix\.(","prefix."},new[]{"(?s)","<|FINAL|>"}};
            var captures=new JArray(); int checks=1;
            foreach(var item in cases)
            {
                string left=(string)optimizer.Invoke(form,new object[]{item[0]}),right=(string)refinement.Invoke(null,new object[]{item[0]});
                if(left!=item[1] || right!=item[1]) throw new Exception("Actual tag contract mismatch: "+item[0]+" => "+left+" / "+right); checks+=2;
                if((string)optimizer.Invoke(form,new object[]{item[0]})!=left || (string)refinement.Invoke(null,new object[]{item[0]})!=right) throw new Exception("Tag extraction is not repeatable"); checks++;
                captures.Add(new JObject { ["input"]=item[0]==null?JValue.CreateNull():new JValue(item[0]),["optimizer"]=left,["refinement"]=right });
            }
            using(var hash=SHA256.Create()) Console.WriteLine("Optimization tag SHA256="+BitConverter.ToString(hash.ComputeHash(Encoding.UTF8.GetBytes(captures.ToString(Formatting.None)))).Replace("-","").ToLowerInvariant());
            Console.WriteLine("Optimization tags passed: "+checks+" actual two-owner/repetition checks; "+captures.Count+" captures; no controls, IO, model requests or UI actions.");
            return 0;
        }
        catch(Exception ex) { Console.Error.WriteLine(ex); return 1; }
    }
}
