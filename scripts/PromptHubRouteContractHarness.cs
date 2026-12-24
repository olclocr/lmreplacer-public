using System;
using System.Collections.Generic;
using LMReplacer;

public sealed class PromptHubRouteProbe : PromptHubClientBase
{
    public PromptHubRouteProbe(string baseUrl) : base(baseUrl)
    {
    }

    public string PromptUrl(Guid promptId, string creatorId, string suffix)
    {
        return BuildPromptByIdUrl(promptId, creatorId, suffix);
    }

    public string AppendUserId(string url, string userId)
    {
        return AppendQueryParameter(url, "user_id", userId);
    }
}

public static class PromptHubRouteContractHarness
{
    private static readonly Guid PromptId =
        new Guid("11111111-2222-3333-4444-555555555555");

    public static int Main(string[] args)
    {
        ContractTestRuntime.Verify();
        string fixtureRoot=System.IO.Path.GetFullPath(args[0]).TrimEnd('\\')+"\\", sandbox=System.IO.Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
        if(!fixtureRoot.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) || !System.IO.Path.GetFileName(args[0]).StartsWith("hub-route-") || !string.Equals(fixtureRoot,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase)) throw new Exception("Owned GUID fixture required.");
        string localPath=System.IO.Path.Combine(fixtureRoot,"default_settings.local.json");
        var defaults=Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(localPath)); defaults["bootstrap_webhub_url"]=""; defaults["server_settings"]["prompt_hub_url"]=""; System.IO.File.WriteAllText(localPath,defaults.ToString());
        SettingsService.Instance.SaveServerSettings(new ServerSettings { LogPayloads=true,PromptHubUrl="",ApiKey=null,OcrApiKey=null });
        var probe = new PromptHubRouteProbe("http://localhost:5000/");
        string[] creatorIds =
        {
            "creator with spaces",
            "creator?query",
            "creator#fragment",
            "creator%percent",
            "creator&and",
            "creator/with/slash",
            "creator mix ?#%&/ value"
        };

        foreach (string creatorId in creatorIds)
        {
            AssertPromptUrl(
                probe.PromptUrl(PromptId, creatorId, null),
                creatorId,
                null,
                null);
            AssertPromptUrl(
                probe.PromptUrl(PromptId, creatorId, "lastrun"),
                creatorId,
                "lastrun",
                null);
            AssertPromptUrl(
                probe.AppendUserId(
                    probe.PromptUrl(PromptId, creatorId, "like-state"),
                    "route user/?#%&"),
                creatorId,
                "like-state",
                "route user/?#%&");
        }

        Console.WriteLine(
            "Prompt Hub route contract passed for " +
            creatorIds.Length +
            " creator IDs.");
        return 0;
    }

    private static void AssertPromptUrl(
        string url,
        string expectedCreatorId,
        string suffix,
        string expectedUserId)
    {
        var uri = new Uri(url);
        string expectedPath = "/api/prompts/by-id/" + PromptId.ToString("D");
        if (!string.IsNullOrEmpty(suffix))
        {
            expectedPath += "/" + suffix;
        }

        if (!string.Equals(
                expectedPath,
                uri.AbsolutePath,
                StringComparison.Ordinal))
        {
            throw new Exception(
                "Unexpected path for creator '" +
                expectedCreatorId +
                "': " +
                uri.AbsolutePath);
        }

        Dictionary<string, string> query = ParseQuery(uri.Query);
        AssertQueryValue(query, "creator_id", expectedCreatorId);
        if (expectedUserId != null)
        {
            AssertQueryValue(query, "user_id", expectedUserId);
        }
    }

    private static Dictionary<string, string> ParseQuery(string query)
    {
        var parsed = new Dictionary<string, string>(StringComparer.Ordinal);
        if (string.IsNullOrEmpty(query))
        {
            return parsed;
        }

        foreach (string pair in query.TrimStart('?').Split('&'))
        {
            if (string.IsNullOrEmpty(pair))
            {
                continue;
            }

            string[] parts = pair.Split(new[] { '=' }, 2);
            string name = Uri.UnescapeDataString(parts[0]);
            string value = parts.Length == 2
                ? Uri.UnescapeDataString(parts[1])
                : string.Empty;
            parsed[name] = value;
        }

        return parsed;
    }

    private static void AssertQueryValue(
        Dictionary<string, string> query,
        string name,
        string expected)
    {
        string actual;
        if (!query.TryGetValue(name, out actual))
        {
            throw new Exception("Missing query parameter: " + name);
        }

        if (!string.Equals(expected, actual, StringComparison.Ordinal))
        {
            throw new Exception(
                "Unexpected query value for " +
                name +
                ": '" +
                actual +
                "'");
        }
    }
}
