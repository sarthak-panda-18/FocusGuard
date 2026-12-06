# Focus-Guard

Windows 10 & Windows 11 screen-time tracker and Focus Mode companion built with **WinUI 3 / C# (.NET 8)** and packaged as **MSIX** (`x64`, `x86`, `ARM64`) for the Microsoft Store (`v1.1.3.0`).

- **Microsoft Store**: https://apps.microsoft.com/detail/9NT95FD2SQLJ
- **Project Page**: https://sarthak-panda-18.github.io/FocusGuard/

## Features

- **Screen Time Dashboard**: Tracks active foreground apps and browser domains locally in SQLite (`focusguard.db`) with real site favicons, 7-day trend charts, hourly breakdowns, unlock counts, and CSV export.
- **Focus Mode & Strict Mode**: Quick presets (`25m`, `45m`, `60m`, `90m`), custom durations, Pomodoro work/break cycles, daily Focus Streak, floating mini widget, and Strict Mode locking the Stop button until completion.
- **Website & Category Blocking**: Works unelevated (`asInvoker`) via active browser tab guarding and community `StevenBlack/hosts` extensions (`social-only`, `porn-only`, `gambling-only`) plus offline seeds and custom rules.
- **Study-Only YouTube**: 8-field subject catalog plus custom comma-separated topics that keep educational videos open while blocking YouTube Shorts, gaming, cartoons, and entertainment tabs.
- **Distracting App Blocker & Wellness**: Closes selected distracting apps during Focus Mode and provides configurable 20-20-20 eye wellness reminders.

## Dependencies

Referenced in `FocusGuard.csproj`:
- `H.NotifyIcon.WinUI` (`2.3.2`)
- `LiveChartsCore.SkiaSharpView.WinUI` (`2.2.0`)
- `Microsoft.Data.Sqlite` (`8.0.11`)
- `Microsoft.WindowsAppSDK` (`1.7.250606001`)
- `Microsoft.Windows.SDK.BuildTools` (`10.0.26100.1742`)

## Build & Verify (Windows)

Requires **.NET 8 SDK**, **Visual Studio 2022** with the **Windows application development** workload, and **Windows App SDK 1.7**:

```powershell
# Debug build
dotnet build FocusGuard.csproj -c Debug -p:Platform=x64 -v minimal

# Trimmed Store MSIX packages (x64, x86, ARM64)
msbuild FocusGuard.csproj /t:Restore /p:Configuration=Release /p:Platform=x64
msbuild FocusGuard.csproj /t:Build /p:Configuration=Release /p:Platform=x64 /p:GenerateAppxPackageOnBuild=true /p:AppxBundle=Never /p:UapAppxPackageBuildMode=StoreUpload
```

## Privacy & Diagnostics

- All usage metrics, cached app/site icons, preferences, and Focus logs remain strictly on-device inside `%LocalAppData%\...\LocalState`.
- Non-fatal and unhandled diagnostic traces are written locally to `LocalState\logs\focusguard.log` (rotated at 512 KB) and never uploaded.
- Network requests occur only on-device to fetch optional site favicons and refresh `StevenBlack/hosts` domain lists.
