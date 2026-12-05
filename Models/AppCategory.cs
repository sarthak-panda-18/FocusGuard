namespace FocusGuard.Models;

/// <summary>Application usage categories modeled after Digital Wellbeing / Screen Time.</summary>
public enum AppCategory
{
    Productivity,
    Social,
    Entertainment,
    Games,
    Browsers,
    Development,
    Other
}

/// <summary>Maps common Windows executable names to default categories.</summary>
public static class BuiltInCategoryMapper
{
    private static readonly Dictionary<string, AppCategory> Map = new(StringComparer.OrdinalIgnoreCase)
    {
        // Browsers
        ["chrome"] = AppCategory.Browsers,
        ["msedge"] = AppCategory.Browsers,
        ["firefox"] = AppCategory.Browsers,
        ["brave"] = AppCategory.Browsers,
        ["opera"] = AppCategory.Browsers,
        ["vivaldi"] = AppCategory.Browsers,
        ["arc"] = AppCategory.Browsers,
        ["waterfox"] = AppCategory.Browsers,
        ["zen"] = AppCategory.Browsers,

        // Development
        ["code"] = AppCategory.Development,
        ["vscodium"] = AppCategory.Development,
        ["codium"] = AppCategory.Development,
        ["antigravity"] = AppCategory.Development,
        ["antigravity ide"] = AppCategory.Development,
        ["cursor"] = AppCategory.Development,
        ["windsurf"] = AppCategory.Development,
        ["zed"] = AppCategory.Development,
        ["devenv"] = AppCategory.Development,
        ["rider64"] = AppCategory.Development,
        ["idea64"] = AppCategory.Development,
        ["pycharm64"] = AppCategory.Development,
        ["webstorm64"] = AppCategory.Development,
        ["clion64"] = AppCategory.Development,
        ["goland64"] = AppCategory.Development,
        ["phpstorm64"] = AppCategory.Development,
        ["datagrip64"] = AppCategory.Development,
        ["rustrover64"] = AppCategory.Development,
        ["studio64"] = AppCategory.Development,
        ["windowsterminal"] = AppCategory.Development,
        ["wt"] = AppCategory.Development,
        ["powershell"] = AppCategory.Development,
        ["pwsh"] = AppCategory.Development,
        ["cmd"] = AppCategory.Development,
        ["postman"] = AppCategory.Development,
        ["insomnia"] = AppCategory.Development,
        ["bruno"] = AppCategory.Development,
        ["dbeaver"] = AppCategory.Development,
        ["docker desktop"] = AppCategory.Development,
        ["githubdesktop"] = AppCategory.Development,
        ["fork"] = AppCategory.Development,
        ["gitkraken"] = AppCategory.Development,
        ["sourcetree"] = AppCategory.Development,
        ["sublime_text"] = AppCategory.Development,
        ["wsl"] = AppCategory.Development,

        // Social
        ["discord"] = AppCategory.Social,
        ["telegram"] = AppCategory.Social,
        ["whatsapp"] = AppCategory.Social,
        ["whatsapp.root"] = AppCategory.Social,
        ["slack"] = AppCategory.Social,
        ["teams"] = AppCategory.Social,
        ["ms-teams"] = AppCategory.Social,
        ["signal"] = AppCategory.Social,
        ["snapchat"] = AppCategory.Social,
        ["messenger"] = AppCategory.Social,

        // Entertainment
        ["spotify"] = AppCategory.Entertainment,
        ["vlc"] = AppCategory.Entertainment,
        ["mpv"] = AppCategory.Entertainment,
        ["netflix"] = AppCategory.Entertainment,
        ["primevideo"] = AppCategory.Entertainment,
        ["applemusic"] = AppCategory.Entertainment,
        ["itunes"] = AppCategory.Entertainment,
        ["foobar2000"] = AppCategory.Entertainment,
        ["obs64"] = AppCategory.Entertainment,

        // Games
        ["steam"] = AppCategory.Games,
        ["steamwebhelper"] = AppCategory.Games,
        ["epicgameslauncher"] = AppCategory.Games,
        ["riotclientservices"] = AppCategory.Games,
        ["battle.net"] = AppCategory.Games,
        ["robloxplayerbeta"] = AppCategory.Games,
        ["minecraft"] = AppCategory.Games,
        ["valorant-win64-shipping"] = AppCategory.Games,
        ["cs2"] = AppCategory.Games,

        // Productivity
        ["winword"] = AppCategory.Productivity,
        ["excel"] = AppCategory.Productivity,
        ["powerpnt"] = AppCategory.Productivity,
        ["onenote"] = AppCategory.Productivity,
        ["outlook"] = AppCategory.Productivity,
        ["olk"] = AppCategory.Productivity,
        ["notion"] = AppCategory.Productivity,
        ["obsidian"] = AppCategory.Productivity,
        ["acrobat"] = AppCategory.Productivity,
        ["acrord32"] = AppCategory.Productivity,
        ["notepad"] = AppCategory.Productivity,
        ["notepad++"] = AppCategory.Productivity,
        ["figma"] = AppCategory.Productivity,
    };

    public static AppCategory InferCategory(string processName)
    {
        if (string.IsNullOrWhiteSpace(processName))
            return AppCategory.Other;

        return Map.TryGetValue(processName, out var category)
            ? category
            : AppCategory.Other;
    }
}
