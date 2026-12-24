using System;
using LMReplacer;
using Newtonsoft.Json;

internal static class FollowingActionHarness
{
    private static void Assert(bool condition, string message)
    {
        if (!condition)
        {
            throw new InvalidOperationException(message);
        }
    }

    private static void AssertActionValue(PromptActionType actionType, int expected)
    {
        Assert((int)actionType == expected, actionType + " numeric value changed.");
    }

    public static int Main(string[] args)
    {
        ContractTestRuntime.Verify();
        string fixtureRoot=System.IO.Path.GetFullPath(args[0]).TrimEnd('\\')+"\\", sandbox=System.IO.Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
        if(!fixtureRoot.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) || !System.IO.Path.GetFileName(args[0]).StartsWith("following-action-") || !string.Equals(fixtureRoot,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase)) throw new Exception("Owned GUID fixture required.");
        string localPath=System.IO.Path.Combine(fixtureRoot,"default_settings.local.json");
        var defaults=Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(localPath)); defaults["bootstrap_webhub_url"]=""; defaults["server_settings"]["prompt_hub_url"]=""; System.IO.File.WriteAllText(localPath,defaults.ToString());
        SettingsService.Instance.SaveServerSettings(new ServerSettings { LogPayloads=true,PromptHubUrl="",ApiKey=null,OcrApiKey=null });
        AssertActionValue(PromptActionType.Replace, 0);
        AssertActionValue(PromptActionType.AppendSpace, 1);
        AssertActionValue(PromptActionType.AppendNewline, 2);
        AssertActionValue(PromptActionType.Clipboard, 3);
        AssertActionValue(PromptActionType.None, 4);

        Assert(PromptActionTypeBehavior.AppliesToTarget(PromptActionType.Replace), "Replace must apply to the target.");
        Assert(PromptActionTypeBehavior.AppliesToTarget(PromptActionType.AppendSpace), "AppendSpace must apply to the target.");
        Assert(PromptActionTypeBehavior.AppliesToTarget(PromptActionType.AppendNewline), "AppendNewline must apply to the target.");
        Assert(!PromptActionTypeBehavior.AppliesToTarget(PromptActionType.Clipboard), "Clipboard must not apply to the target.");
        Assert(!PromptActionTypeBehavior.AppliesToTarget(PromptActionType.None), "None must not apply to the target.");
        Assert(PromptActionTypeBehavior.WritesToClipboard(PromptActionType.Clipboard), "Clipboard must write to the clipboard.");
        Assert(!PromptActionTypeBehavior.WritesToClipboard(PromptActionType.None), "None must not write to the clipboard.");
        Assert(PromptActionTypeBehavior.SuppressesTextApplication(PromptActionType.None), "None must suppress result text application.");
        Assert(!PromptActionTypeBehavior.SuppressesTextApplication(PromptActionType.Clipboard), "Clipboard must retain its distinct behavior.");

        Assert(FollowingActionExecutionPlan.FormatActionType(PromptActionType.Clipboard) == "clipboard", "Clipboard label mismatch.");
        Assert(FollowingActionExecutionPlan.FormatActionType(PromptActionType.None) == "none", "None label mismatch.");
        Assert(FollowingActionExecutionPlan.None().ActionType == PromptActionType.None, "No-selection plan must use true None.");

        Assert(PromptActionTypeBehavior.ToCompatibleString(PromptActionType.Clipboard) == "Clipboard", "Clipboard external value mismatch.");
        Assert(PromptActionTypeBehavior.ToCompatibleString(PromptActionType.None) == "NoAction", "None external value must be unambiguous.");

        PromptActionType parsed;
        Assert(PromptActionTypeBehavior.TryParseCompatibleString("None", out parsed) && parsed == PromptActionType.Clipboard, "Legacy None must map to Clipboard.");
        Assert(PromptActionTypeBehavior.TryParseCompatibleString("NoAction", out parsed) && parsed == PromptActionType.None, "NoAction must map to true None.");
        Assert(PromptActionTypeBehavior.TryParseCompatibleString("Clipboard", out parsed) && parsed == PromptActionType.Clipboard, "Clipboard external round trip failed.");
        Assert(!PromptActionTypeBehavior.TryParseCompatibleString("invalid", out parsed), "Invalid external action must be rejected.");

        var legacyHistory = new HistoryItem { FollowingActionActionType = "None" };
        var nonePlan = FollowingActionExecutionPlan.None();
        nonePlan.ApplyToHistory(legacyHistory);
        Assert(legacyHistory.FollowingActionActionType == "NoAction", "New None history must be stored unambiguously.");

        string clipboardJson = JsonConvert.SerializeObject(new FollowingActionPreset { ActionType = PromptActionType.Clipboard });
        string noneJson = JsonConvert.SerializeObject(new FollowingActionPreset { ActionType = PromptActionType.None });
        Assert(clipboardJson.Contains("\"ActionType\":3"), "Clipboard local persistence value changed.");
        Assert(noneJson.Contains("\"ActionType\":4"), "None local persistence value changed.");
        Assert(JsonConvert.DeserializeObject<FollowingActionPreset>("{\"ActionType\":3}").ActionType == PromptActionType.Clipboard, "Legacy numeric 3 must load as Clipboard.");
        Assert(JsonConvert.DeserializeObject<FollowingActionPreset>("{\"ActionType\":4}").ActionType == PromptActionType.None, "Numeric 4 must load as None.");

        Console.WriteLine("Following action type contract checks passed.");
        return 0;
    }
}
