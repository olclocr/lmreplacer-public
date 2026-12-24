using System;
using System.IO;
using System.Linq;
using System.Runtime.Versioning;

[assembly: TargetFramework(".NETFramework,Version=v4.8", FrameworkDisplayName = ".NET Framework 4.8")]

internal static class ContractTestRuntime
{
    public static void Verify()
    {
        var application = (TargetFrameworkAttribute)Attribute.GetCustomAttribute(typeof(LMReplacer.ServerSettings).Assembly, typeof(TargetFrameworkAttribute));
        string target = AppDomain.CurrentDomain.SetupInformation.TargetFrameworkName;
        if (application == null || target != application.FrameworkName)
            throw new InvalidOperationException("Contract harness target framework does not match the application: " + target);
        string applicationConfig = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "LMReplacer.exe.config");
        string harnessConfig = AppDomain.CurrentDomain.SetupInformation.ConfigurationFile;
        if (!File.Exists(harnessConfig) || !File.ReadAllBytes(applicationConfig).SequenceEqual(File.ReadAllBytes(harnessConfig)))
            throw new InvalidOperationException("Contract harness must load the application's exact runtime configuration.");
        Console.WriteLine("Contract runtime verified: " + target + "; application config/binding redirects match.");
    }
}
