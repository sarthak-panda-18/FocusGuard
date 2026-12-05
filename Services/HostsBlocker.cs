using System.Diagnostics;
using System.Security.Principal;
using System.Text;
using System.Text.RegularExpressions;

namespace FocusGuard.Services;

/// <summary>
/// Optional hosts-file blocker that activates only when the user explicitly runs Focus-Guard
/// as Administrator via Windows. Uses strict domain validation, cross-process mutex locking,
/// atomic writes, and preserves all unrelated hosts entries between marker lines.
/// </summary>
public sealed partial class HostsBlocker
{
    private const string Begin = "# >>> FocusGuard BEGIN";
    private const string End = "# <<< FocusGuard END";
    private const string MutexName = @"Local\FocusGuardHostsMutex";

    private static string HostsPath =>
        Path.Combine(Environment.SystemDirectory, "drivers", "etc", "hosts");

    public static bool IsAdministrator()
    {
        using var identity = WindowsIdentity.GetCurrent();
        return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    /// <summary>Throws UnauthorizedAccessException when not running as administrator.</summary>
    public void Apply(IEnumerable<string> domains)
    {
        if (!IsAdministrator())
            throw new UnauthorizedAccessException("Administrator permission is required to edit the hosts file.");

        var validated = domains
            .Select(d => d.Trim().ToLowerInvariant())
            .Where(IsValidDomain)
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(x => x, StringComparer.OrdinalIgnoreCase)
            .ToArray();

        using var mutex = new Mutex(false, MutexName);
        var acquired = false;
        try
        {
            acquired = mutex.WaitOne(TimeSpan.FromSeconds(5));
            var existing = File.Exists(HostsPath) ? File.ReadAllText(HostsPath) : string.Empty;
            var cleaned = StripBlock(existing);

            var sb = new StringBuilder(cleaned.TrimEnd());
            sb.AppendLine().AppendLine().AppendLine(Begin);
            foreach (var d in validated)
            {
                // Block both IPv4 and IPv6 so dual-stack resolvers do not slip past AAAA lookups.
                sb.Append("0.0.0.0 ").AppendLine(d);
                sb.Append(":: ").AppendLine(d);
                if (!d.StartsWith("www.", StringComparison.OrdinalIgnoreCase))
                {
                    sb.Append("0.0.0.0 www.").AppendLine(d);
                    sb.Append(":: www.").AppendLine(d);
                }
            }
            sb.AppendLine(End);

            WriteHostsAtomic(sb.ToString());
            FlushDns();
        }
        finally
        {
            if (acquired) mutex.ReleaseMutex();
        }
    }

    /// <summary>Removes everything FocusGuard added. Safe to call at any time; does nothing without admin rights.</summary>
    public void Clear()
    {
        if (!IsAdministrator() || !File.Exists(HostsPath)) return;

        using var mutex = new Mutex(false, MutexName);
        var acquired = false;
        try
        {
            acquired = mutex.WaitOne(TimeSpan.FromSeconds(5));
            var text = File.ReadAllText(HostsPath);
            if (!text.Contains(Begin, StringComparison.Ordinal)) return;
            WriteHostsAtomic(StripBlock(text).TrimEnd() + Environment.NewLine);
            FlushDns();
        }
        finally
        {
            if (acquired) mutex.ReleaseMutex();
        }
    }

    private static bool IsValidDomain(string domain) =>
        domain.Length is >= 3 and <= 253 && DomainRegex().IsMatch(domain);

    private static string StripBlock(string text)
    {
        var start = text.IndexOf(Begin, StringComparison.Ordinal);
        if (start < 0) return text;
        var end = text.IndexOf(End, start, StringComparison.Ordinal);
        if (end < 0) return text[..start]; // broken block: drop from the start marker
        end += End.Length;
        return text[..start] + text[end..].TrimStart('\r', '\n');
    }

    private static void WriteHostsAtomic(string content)
    {
        var dir = Path.GetDirectoryName(HostsPath)!;
        var tempPath = Path.Combine(dir, $"hosts.focusguard.{Guid.NewGuid():N}.tmp");

        try
        {
            var info = new FileInfo(HostsPath);
            if (info.Exists && info.IsReadOnly) info.IsReadOnly = false;

            File.WriteAllText(tempPath, content, new UTF8Encoding(false));
            File.Move(tempPath, HostsPath, overwrite: true);
        }
        catch
        {
            if (File.Exists(tempPath))
            {
                try { File.Delete(tempPath); } catch { }
            }
            File.WriteAllText(HostsPath, content, new UTF8Encoding(false));
        }
    }

    private static void FlushDns()
    {
        try
        {
            using var p = Process.Start(new ProcessStartInfo("ipconfig", "/flushdns")
            {
                CreateNoWindow = true,
                UseShellExecute = false,
                WindowStyle = ProcessWindowStyle.Hidden,
            });
            p?.WaitForExit(5000);
        }
        catch { /* best effort */ }
    }

    [GeneratedRegex(@"^(?:[a-z0-9](?:[a-z0-9-]{0,61}[a-z0-9])?\.)+[a-z]{2,63}$", RegexOptions.IgnoreCase)]
    private static partial Regex DomainRegex();
}
