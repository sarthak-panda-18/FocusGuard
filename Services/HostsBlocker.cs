using System.Diagnostics;
using System.Security.Principal;
using System.Text;

namespace FocusGuard.Services;

/// <summary>
/// Blocks websites system-wide (all browsers) by pointing domains to 0.0.0.0 in the Windows hosts file.
/// Everything we add sits between two marker lines so we can remove it cleanly.
/// </summary>
public sealed class HostsBlocker
{
    private const string Begin = "# >>> FocusGuard BEGIN";
    private const string End = "# <<< FocusGuard END";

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

        var cleaned = StripBlock(File.ReadAllText(HostsPath));

        var sb = new StringBuilder(cleaned.TrimEnd());
        sb.AppendLine().AppendLine().AppendLine(Begin);
        foreach (var d in domains.OrderBy(x => x, StringComparer.OrdinalIgnoreCase))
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

        WriteHosts(sb.ToString());
        FlushDns();
    }

    /// <summary>Removes everything FocusGuard added. Safe to call at any time; does nothing without admin rights.</summary>
    public void Clear()
    {
        if (!IsAdministrator() || !File.Exists(HostsPath)) return;
        var text = File.ReadAllText(HostsPath);
        if (!text.Contains(Begin)) return;
        WriteHosts(StripBlock(text).TrimEnd() + Environment.NewLine);
        FlushDns();
    }

    private static string StripBlock(string text)
    {
        var start = text.IndexOf(Begin, StringComparison.Ordinal);
        if (start < 0) return text;
        var end = text.IndexOf(End, start, StringComparison.Ordinal);
        if (end < 0) return text[..start]; // broken block: drop from the start marker
        end += End.Length;
        return text[..start] + text[end..].TrimStart('\r', '\n');
    }

    private static void WriteHosts(string content)
    {
        var info = new FileInfo(HostsPath);
        if (info.IsReadOnly) info.IsReadOnly = false;
        File.WriteAllText(HostsPath, content, new UTF8Encoding(false));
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
}
