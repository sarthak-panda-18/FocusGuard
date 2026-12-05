using Windows.Storage;

namespace FocusGuard.Services;

public enum Category { Social, Adult, Gambling }

/// <summary>
/// Supplies domains to block. Automatically downloads community StevenBlack/hosts extensions
/// on first use (with an expanded built-in offline seed fallback).
/// </summary>
public sealed class BlocklistService
{
    private static readonly Dictionary<Category, string> Urls = new()
    {
        [Category.Social]   = "https://raw.githubusercontent.com/StevenBlack/hosts/master/alternates/social-only/hosts",
        [Category.Adult]    = "https://raw.githubusercontent.com/StevenBlack/hosts/master/alternates/porn-only/hosts",
        [Category.Gambling] = "https://raw.githubusercontent.com/StevenBlack/hosts/master/alternates/gambling-only/hosts",
    };

    private static readonly Dictionary<Category, string[]> Seed = new()
    {
        [Category.Social] =
        [
            "facebook.com", "m.facebook.com", "fb.com", "instagram.com", "twitter.com", "x.com",
            "tiktok.com", "m.tiktok.com", "snapchat.com", "reddit.com", "old.reddit.com", "new.reddit.com",
            "pinterest.com", "tumblr.com", "discord.com", "discordapp.com", "web.whatsapp.com",
            "web.telegram.org", "t.me", "linkedin.com", "threads.net", "9gag.com", "twitch.tv", "bsky.app"
        ],
        [Category.Adult] =
        [
            "pornhub.com", "rt.pornhub.com", "es.pornhub.com", "fr.pornhub.com", "de.pornhub.com",
            "xvideos.com", "xvideos2.com", "xvideos3.com", "xvideos.desi",
            "xnxx.com", "xnxx2.com", "xnxx3.com", "xnxx.tv", "xnxx.health",
            "xhamster.com", "xhamster2.com", "xhamster3.com", "xhamster19.com", "xhamster42.desi", "xhamster.desi",
            "redtube.com", "youporn.com", "onlyfans.com", "fansly.com", "chaturbate.com", "stripchat.com",
            "spankbang.com", "eporner.com", "hqporner.com", "tnaflix.com", "tube8.com", "youjizz.com",
            "brazzers.com", "bangbros.com", "naughtyamerica.com", "realitykings.com", "motherless.com",
            "beeg.com", "txxx.com", "drtuber.com", "thumbzilla.com", "sunporno.com", "porn.com",
            "sex.com", "cam4.com", "bongacams.com", "livejasmin.com", "myfreecams.com", "camsoda.com",
            "rule34.xxx", "rule34.paheal.net", "nhentai.net", "hanime.tv", "hentaihaven.xxx", "e-hentai.org",
            "gelbooru.com", "danbooru.donmai.us", "literotica.com", "fapello.com", "simpcity.su",
            "indianpornvideos.com", "desipapa.com", "fsiblog.com", "fsiblog3.com", "desisexy.com",
            "kamababa.desi", "hindiporn.com", "masahub.net", "malluporn.org", "sexvid.xxx",
            "bhabhiporn.com", "antarvasna.com"
        ],
        [Category.Gambling] =
        [
            "bet365.com", "stake.com", "stake.us", "stake.bet", "stake.games",
            "draftkings.com", "fanduel.com", "1xbet.com", "1xbet.in",
            "betway.com", "betway.in", "888casino.com", "pokerstars.com", "williamhill.com", "betfair.com",
            "bovada.lv", "betmgm.com", "caesars.com", "unibet.com", "ladbrokes.com", "paddypower.com",
            "roobet.com", "rollbit.com", "duelbits.com", "bc.game", "partypoker.com",
            "parimatch.com", "parimatch.in", "pari-match.in", "dafabet.com", "dafabet.in",
            "mostbet.com", "mostbet.in", "melbet.com", "melbet.in", "10cric.com", "10cric.in",
            "lotus365.com", "lotus365.in", "fairplay.club", "fairplay247.in",
            "4rabet.com", "4rabet.in", "rajbet.com", "pin-up.casino", "betwinner.com",
            "satbet.com", "kheloyar.net", "jungleerummy.com", "rummycircle.com", "a23.com",
            "pokerbaazi.com", "adda52.com", "dream11.com", "my11circle.com", "mpl.live",
            "winzogames.com", "zupee.com", "indiabet.com", "mahadevbook.com", "reddyanna.com",
            "casinodays.com", "leovegas.com", "22bet.com", "linebet.com", "megapari.com",
            "fun88.com", "damanclub.in", "tirangagames.in", "91club.com"
        ],
    };

    private readonly HttpClient _http = CreateHttpClient();

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = TimeSpan.FromSeconds(25) };
        client.DefaultRequestHeaders.UserAgent.ParseAdd("FocusGuard/1.1");
        return client;
    }

    public static IReadOnlyList<string> GetSeedDomains(Category cat) => Seed[cat];

    private static string PathFor(Category c) =>
        Path.Combine(ApplicationData.Current.LocalFolder.Path, $"blocklist-{c}.txt");

    public async Task<bool> RefreshAsync()
    {
        var results = await Task.WhenAll(Enum.GetValues<Category>().Select(RefreshCategoryAsync));
        return results.All(ok => ok);
    }

    public async Task<HashSet<string>> GetDomainsAsync(IEnumerable<Category> categories, bool includeCachedLists = true)
    {
        var result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var staleCategories = new List<Category>();

        foreach (var cat in categories)
        {
            foreach (var d in Seed[cat]) result.Add(d);

            var path = PathFor(cat);
            var isStale = !File.Exists(path) ||
                          (DateTime.UtcNow - File.GetLastWriteTimeUtc(path)) > TimeSpan.FromDays(7);
            if (isStale)
                staleCategories.Add(cat);

            if (includeCachedLists && File.Exists(path))
            {
                foreach (var d in await File.ReadAllLinesAsync(path))
                {
                    if (!string.IsNullOrWhiteSpace(d))
                        result.Add(d);
                }
            }
        }

        // Refresh missing/stale blocklists asynchronously so Start Focus never blocks on GitHub HTTP timeouts.
        if (staleCategories.Count > 0)
            _ = Task.Run(() => RefreshCategoriesInBackgroundAsync(staleCategories));

        return result;
    }

    private async Task RefreshCategoriesInBackgroundAsync(IReadOnlyList<Category> categories)
    {
        foreach (var cat in categories)
            await RefreshCategoryAsync(cat);
    }

    private async Task<bool> RefreshCategoryAsync(Category cat)
    {
        try
        {
            var text = await _http.GetStringAsync(Urls[cat]);
            await File.WriteAllLinesAsync(PathFor(cat), ParseHosts(text));
            return true;
        }
        catch
        {
            return false;
        }
    }

    private static IEnumerable<string> ParseHosts(string text)
    {
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.Length == 0 || line[0] == '#') continue;
            var parts = line.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
            if (parts.Length < 2) continue;
            if (parts[0] != "0.0.0.0" && parts[0] != "127.0.0.1") continue;
            var host = parts[1].ToLowerInvariant();
            if (host is "localhost" or "0.0.0.0" or "broadcasthost" or "local") continue;
            if (!host.Contains('.')) continue;
            yield return host;
        }
    }
}
