# FocusGuard

Windows screen-time tracker and Focus Mode that blocks social media, adult and gambling sites, and distracting apps. Built with WinUI 3 / C# (.NET 8), packaged as MSIX for the Microsoft Store.

## What it does

- **Focus Mode**: choose a length, pick categories, start. Blocking lifts automatically when the timer ends.
- **Strict mode**: the Stop button is disabled until the timer ends. Sessions survive closing and reopening the app.
- **Website blocking**: writes blocked domains to the Windows hosts file, so it applies in every browser. Lists come from the community StevenBlack hosts extensions (social, porn, gambling), refreshed with "Update blocklists", plus a small built-in list that works offline.
- **App blocking**: closes listed apps (Discord, Telegram, WhatsApp, Steam and others) while focus is on. Edit the list in `Services/AppBlocker.cs`.
- **Screen time**: counts time per foreground app, skips idle time (5+ minutes without input), and stores data only on the PC.

## Build and run

1. Install Visual Studio 2022 with the **Windows application development** workload (includes WinUI 3 and Windows App SDK tooling).
2. Open `FocusGuard.csproj`. Update the two NuGet packages to the latest stable versions.
3. Run it. For website blocking, right-click the built app and choose **Run as administrator**.

## Known limits (read before publishing)

- **Administrator rights.** Editing the hosts file needs elevation, and a Store-packaged app cannot request it automatically. Today the user must start the app as administrator for website blocking. App blocking and screen time work without it. A more polished fix is a separate Windows service or a browser extension for the web-blocking part, which is the main item to add after this MVP.
- **Bypasses.** Hosts-file blocking can be bypassed by a VPN, a proxy, or a browser that uses its own DNS settings. Strict mode stops the Stop button, not Task Manager. For tougher protection, add a local DNS filter or a Windows service with a Windows Filtering Platform rule.
- **Blocklist accuracy.** Community lists miss new domains and may block some you want. Review them.
- **Windows only.** Targets Windows 10 1809 and later on x64, x86 and ARM64. It does not run on macOS, phones or Xbox.
- **Not compiled or tested.** This code was written without a Windows machine, so expect to fix small compile errors on first build.

## Publishing to the Microsoft Store

1. Register a developer account at Partner Center (a one-time registration fee applies).
2. Reserve the app name **FocusGuard** (or your own).
3. Copy the identity values from Partner Center (Product management > Product identity) into `Package.appxmanifest`: `Identity Name`, `Publisher` and `PublisherDisplayName`.
4. Replace the blue placeholder icons in `Assets/` with real artwork (Store logo, 44x44, 150x150, 310x150 and splash screen). Ideally add 300x300 or larger for the listing.
5. In Visual Studio: right-click the project > **Publish > Create App Packages > Microsoft Store**, select x86, x64 and ARM64, and build the `.msixupload`.
6. Run the **Windows App Certification Kit** on the package and fix anything it reports.
7. In Partner Center create a submission: upload the package, add the description, screenshots, age rating questionnaire, and a **privacy policy URL** (say plainly that usage data stays on the device and nothing is uploaded).
8. The `runFullTrust` capability is restricted. In the submission notes explain that it is needed to edit the hosts file for website blocking and to end user-selected distracting apps. Expect extra review for this.
9. Submit and wait for certification, then fix any rejection reasons and resubmit.

## Next steps

Password-protected settings, schedules, per-app time limits, weekly reports, a custom block list editor, an "always block adult and gambling" mode, and a service-based blocker that removes the run-as-administrator step.
