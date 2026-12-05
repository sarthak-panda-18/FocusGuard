# Privacy Policy for FocusGuard

**Effective Date:** 28 November 2026  
**Publisher:** Sarthak Panda
**Contact:** sarthakpanda.1202@gmail.com
**Website:** https://github.com/sarthak-panda-18/FocusGuard


FocusGuard is a Windows desktop productivity, screen-time tracking, and website/app focus blocking application. Your privacy is fundamental to how FocusGuard is designed: **all personal usage data stays locally on your device.**

---

## 1. Information FocusGuard Stores Locally

FocusGuard does **not** require an account and does **not** collect, upload, or transmit your personal information to any server operated by us or third parties.

To provide its core features, FocusGuard stores the following data **exclusively on your Windows device** inside the app's local Windows application storage (`ApplicationData.Current.LocalFolder` and `LocalSettings`):

- **Application & Domain Screen-Time Metrics:** The foreground window's executable/process name, display name, canonical domain name (for example, `github.com`), assigned category (for example, `Productivity`, `Browsers`, `Games`, `Entertainment`, `Social`, `Development`, or `Other`), and active foreground usage duration aggregated by day and hour in a local SQLite database (`focusguard.db`).
- **Cached Application Icons:** PNG icons extracted locally from installed desktop applications so your Dashboard displays recognizable icons without repeated disk lookups.
- **User Preferences & Wellness Settings:** Your chosen theme, startup and system-tray preferences, idle timeout threshold, data retention window, 20-20-20 break reminder preferences, and active Focus Mode timer/category settings.
- **Cached Domain Blocklists:** Local copies of open-source domain lists used during active Focus Mode sessions (`blocklists/`).

FocusGuard does **not** record keystrokes, take screenshots, capture webcam/microphone input, or log full URL paths or webpage contents. Window titles are checked **in memory only** to resolve canonical domain names and close distracting browser tabs matching your selected blocked categories. Nothing is ever transmitted to external servers.

---

## 2. Network Access

FocusGuard operates offline by default and includes built-in fallback domain lists.

When updating website blocklists for Focus Mode, FocusGuard makes read-only HTTPS GET requests exclusively to the public open-source `StevenBlack/hosts` repository hosted on GitHub (`https://raw.githubusercontent.com/...`) to refresh Adult, Gambling, and Social domain lists. No analytics, device identifiers, usage logs, or personal data are included in those requests.

---

## 3. Data Sharing, Analytics, and Advertising

- **No Data Selling or Sharing:** We never sell, rent, trade, or share your data with third parties.
- **No Telemetry or Trackers:** FocusGuard contains no advertising SDKs, no behavioral analytics, and no remote crash-reporting services.

---

## 4. System Permissions & Local Changes

FocusGuard operates strictly unelevated (`asInvoker`) with standard desktop capabilities (`runFullTrust` and `internetClient`) to:

- Close blocked desktop apps or distracting browser tabs matching active Focus categories.
- Query the active foreground process handle and window title solely on-device to calculate screen time and website categories.
- Optionally update the local Windows `hosts` file (`%SystemRoot%\System32\drivers\etc\hosts`) between `# >>> FocusGuard BEGIN` and `# <<< FocusGuard END` **only** if a user explicitly chooses to run FocusGuard as Administrator via Windows.

---

## 5. Data Retention, Export, and Deletion

- **Automatic Retention Cleanup:** Daily screen-time records older than your configured retention period (default: 90 days) are automatically deleted from the local SQLite database.
- **User-Initiated Export:** You may export your local usage summary as a CSV file at any time from Settings. Exported files remain wherever you choose to save them on your device.
- **Deleting All Data:** You can permanently delete all locally stored FocusGuard screen-time history, cached icons, and settings at any time by uninstalling FocusGuard through Windows Settings (`Apps > Installed apps > FocusGuard > Uninstall`), or by clearing its local package folder.

---

## 6. Children's Privacy

FocusGuard does not knowingly collect personal information from anyone, including children under 13 (or the applicable age in your jurisdiction), because all tracking data remains strictly on the user's local device.

---

## 7. Changes to This Privacy Policy

If we update this Privacy Policy, we will update the Effective Date above and publish the revised policy alongside our Microsoft Store listing and repository.

---

## 8. Contact Us

If you have questions about this Privacy Policy or FocusGuard's local data handling, contact:

- **Developer / Publisher:** Sarthak Panda  
- **Email:** sarthakpanda.1202@gmail.com  
- **Website:** https://github.com/sarthak-panda-18/FocusGuard
