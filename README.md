# LMReplacer

LMReplacer is a Windows Forms app for applying reusable prompts to selected text. It supports OCR, speech input and an optional Python WebHub for sharing prompts.

## Build on Windows

Install Visual Studio 2022 Build Tools with the .NET desktop workload, .NET Framework 4.8 targeting pack, Windows 10 or 11 SDK and NuGet CLI. From the repository root in PowerShell, run

```powershell
powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\scripts\build_release.ps1 -NuGetPath (Get-Command nuget.exe).Source
```

Run `LMReplacer\bin\Release\LMReplacer.exe` from its output folder. The build updates the local manifest timestamp.

## Configuration and privacy

The sample settings point to localhost. Configure your own model endpoint before using AI features. Review payload logging and disable it before handling sensitive content. Model requests can include selected text, screenshots or transcripts. Use synthetic data for testing. Keep credentials and private settings out of commits.

See the [prompt guide](source/PromptGuide.md) and [tool guide](source/ToolGuide.md).

## License

[MIT](LICENSE). Third-party components retain their [own notices](source/ThirdPartyNotices).
