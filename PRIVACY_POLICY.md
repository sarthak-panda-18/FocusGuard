# Privacy Policy for FocusGuard

**Effective Date:** [28th November 2026]  
**Publisher:** [Sarthak Panda]  
**Contact:** [sarthakpanda.1202@gmail.com]
**Website:** [https://github.com/sarthak-panda-18/FocusGuard]


FocusGuard is a Windows desktop productivity, screen-time tracking, and website/app focus blocking application. Your privacy is fundamental to how FocusGuard is designed: **all personal usage data stays locally on your device.**

---

## 1. Information FocusGuard Stores Locally

FocusGuard does **not** require an account and does **not** collect, upload, or transmit your personal information to any server operated by us or third parties.

To provide its core features, FocusGuard stores the following data **exclusively on your Windows device** inside the app's local Windows application storage (`ApplicationData.Current.LocalFolder` and `LocalSettings`):

- **Application Screen-Time Metrics:** The foreground window's executable/process name, display name, assigned category (for example, `Productivity`, `Browsers`, `Games`, `Entertainment`, `Social`, `Development`, or `Other`), and active foreground usage duration aggregated by day and hour in a local SQLite database (`focusguard.db`).
- **Cached Application Icons:** PNG icons extracted locally from installed desktop applications so your Dashboard and Apps list display recognizable icons without repeated disk lookups.
- **User Preferences & Limits:** Your chosen theme, startup and system-tray preferences, idle timeout threshold, data retention window, custom daily per-app time limits, and active Focus Mode timer/category settings.
- **Cached Domain Blocklists:** Local copies of open-source domain lists used during active Focus Mode sessions (`blocklists/`).

FocusGuard does **not** record keystrokes, take screenshots, capture webcam/microphone input, or log full URLs or webpage contents. Window titles are checked **in memory only** during an active Focus Mode session solely to detect and close browser tabs matching your selected blocked categories and are never written to disk or transmitted.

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

To enforce strict Focus Mode sessions, FocusGuard requires full-trust desktop permissions and Windows administrator elevation (`runFullTrust` / `allowElevation`) to:

- Temporarily add blocked domain entries between `# FocusGuard Start` and `# FocusGuard End` in your local Windows `hosts` file (`%SystemRoot%\System32\drivers\etc\hosts`) while Focus Mode is active, and automatically remove them when Focus Mode ends or the app stops.
- Close blocked desktop apps or distracting browser tabs matching active Focus categories.
- Query the active foreground process handle solely to calculate on-device screen time.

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

- **Developer / Publisher:** [Insert Developer / Company Name]  
- **Email:** [Insert Support Email Address]  
- **Website:** [Insert Website or Repository URL]
