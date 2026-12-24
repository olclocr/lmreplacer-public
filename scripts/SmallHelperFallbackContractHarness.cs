using System;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;
using LMReplacer;

public static class SmallHelperFallbackContractHarness
{
    public static int Main(string[] args)
    {
        ContractTestRuntime.Verify();
        string fixtureRoot=System.IO.Path.GetFullPath(args[0]).TrimEnd('\\')+"\\", sandbox=System.IO.Path.GetFullPath(args[1]).TrimEnd('\\')+"\\";
        if(!fixtureRoot.StartsWith(sandbox,StringComparison.OrdinalIgnoreCase) || !System.IO.Path.GetFileName(args[0]).StartsWith("helper-contract-") || !string.Equals(fixtureRoot,AppDomain.CurrentDomain.BaseDirectory,StringComparison.OrdinalIgnoreCase)) throw new Exception("Owned GUID fixture required.");
        string localPath=System.IO.Path.Combine(fixtureRoot,"default_settings.local.json");
        var defaults=Newtonsoft.Json.Linq.JObject.Parse(System.IO.File.ReadAllText(localPath)); defaults["bootstrap_webhub_url"]=""; defaults["server_settings"]["prompt_hub_url"]=""; System.IO.File.WriteAllText(localPath,defaults.ToString());
        SettingsService.Instance.SaveServerSettings(new ServerSettings { LogPayloads=true,PromptHubUrl="",ApiKey=null,OcrApiKey=null });
        AssertApplicationVersionTryApiReturnsCurrentValues();
        AssertLoggingServiceWritesQueuedEntries();
        AssertSttLogServiceTryReadsLastSession();
        AssertHistoryLoadFailureIsQuarantinedBeforeSave();
        AssertNullHistoryRootIsTreatedAsFailedLoad();
        Console.WriteLine("Small helper fallback contract checks passed.");
        return 0;
    }

    private static void AssertApplicationVersionTryApiReturnsCurrentValues()
    {
        var owner=typeof(ServerSettings).Assembly.GetType("LMReplacer.ApplicationVersionInfo");
        object[] version={null,null};
        if(!(bool)owner.GetMethod("TryGetCurrentVersion").Invoke(null,version) || string.IsNullOrWhiteSpace((string)version[0])) throw new Exception("Actual application version did not resolve: "+version[1]);
        object[] build={default(DateTime),null};
        if(!(bool)owner.GetMethod("TryGetBuildTime").Invoke(null,build)) throw new Exception("Actual build time did not resolve: "+build[1]);
    }

    private static void AssertLoggingServiceWritesQueuedEntries()
    {
        string root = NewAppRoot();

        LoggingService.StartLogger();
        try
        {
            LoggingService.AppendToLog("Helper Harness", "queued entry");
            WaitUntil(
                () => File.Exists(SettingsService.LogFilePath) &&
                    ReadSharedText(SettingsService.LogFilePath).Contains("queued entry"),
                "logging service to write queued entry");
        }
        finally
        {
            LoggingService.StopLogger();
        }
    }

    private static void AssertSttLogServiceTryReadsLastSession()
    {
        string root = NewAppRoot();

        SttLogService.AppendSession(new SttSessionLogEntry
        {
            Timestamp = new DateTime(2026, 6, 16, 9, 0, 0),
            RecordingDuration = TimeSpan.FromSeconds(2),
            ModeLabel = "Harness",
            TranscriptText = "raw transcript",
            AutorunPromptName = "none",
            PostProcessingResult = "processed",
            Notes = "notes"
        });

        string block;
        string failure;
        if (!SttLogService.TryGetLastSessionBlock(out block, out failure))
        {
            throw new Exception("Expected STT session block read to succeed: " + failure);
        }

        AssertContains(block, "raw transcript", "STT session block");
        AssertContains(SttLogService.GetLastSessionClipboardText(), "processed", "STT clipboard text");
    }

    private static void AssertHistoryLoadFailureIsQuarantinedBeforeSave()
    {
        string root = NewAppRoot();
        string historyPath = Path.Combine(root, "history.json");
        foreach(string prior in Directory.GetFiles(root,"history.json*")) File.Delete(prior);
        File.WriteAllText(historyPath, "{ invalid history json", Encoding.UTF8);

        var service = (HistoryService)Activator.CreateInstance(typeof(HistoryService), true);
        if (service.GetHistory().Count != 0)
        {
            throw new Exception("Malformed history should load as an empty fallback list.");
        }

        if (File.Exists(historyPath))
        {
            throw new Exception("Malformed history.json should be moved before fallback history is returned.");
        }

        string backup = FindSingleBackup(historyPath);
        AssertContains(ReadSharedText(backup), "invalid history json", "history backup");

        service.AddToHistory(new HistoryItem { ReplacementText = "replacement" });
        WaitUntil(
            () => File.Exists(historyPath) &&
                ReadSharedText(historyPath).Contains("replacement"),
            "history replacement save");

        if (!File.Exists(backup))
        {
            throw new Exception("History recovery backup should remain after replacement save.");
        }
    }

    private static void AssertNullHistoryRootIsTreatedAsFailedLoad()
    {
        string root = NewAppRoot();
        string historyPath = Path.Combine(root, "history.json");
        foreach(string prior in Directory.GetFiles(root,"history.json*")) File.Delete(prior);
        File.WriteAllText(historyPath, "null", Encoding.UTF8);

        var service = (HistoryService)Activator.CreateInstance(typeof(HistoryService), true);
        if (service.GetHistory().Count != 0)
        {
            throw new Exception("Null history root should load as an empty fallback list.");
        }

        FindSingleBackup(historyPath);
    }

    private static string NewAppRoot() => SettingsService.AppFolderPath;

    private static string ReadSharedText(string path)
    {
        using(var file=new FileStream(path,FileMode.Open,FileAccess.Read,FileShare.ReadWrite|FileShare.Delete))
        using(var reader=new StreamReader(file,Encoding.UTF8)) return reader.ReadToEnd();
    }

    private static string FindSingleBackup(string originalPath)
    {
        string directory = Path.GetDirectoryName(originalPath);
        string pattern = Path.GetFileName(originalPath) + ".load-failed-*.bak";
        string[] backups = Directory.GetFiles(directory, pattern);
        if (backups.Length != 1)
        {
            throw new Exception(
                "Expected exactly one backup for " +
                originalPath +
                " but found " +
                backups.Length +
                ".");
        }

        return backups[0];
    }

    private static void WaitUntil(Func<bool> condition, string description)
    {
        DateTime deadline = DateTime.UtcNow.AddSeconds(5);
        while (DateTime.UtcNow < deadline)
        {
            if (condition())
            {
                return;
            }

            Thread.Sleep(50);
        }

        throw new TimeoutException("Timed out waiting for " + description + ".");
    }

    private static void AssertContains(string text, string expected, string label)
    {
        if (text == null || text.IndexOf(expected, StringComparison.OrdinalIgnoreCase) < 0)
        {
            throw new Exception(label + " did not contain '" + expected + "'. Actual: " + text);
        }
    }
}
