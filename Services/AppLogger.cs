using System.Text;
using Windows.Storage;

namespace FocusGuard.Services;

/// <summary>Lightweight thread-safe local diagnostic logger (rotated at 512 KB, never uploads).</summary>
public static class AppLogger
{
    private const long MaxLogBytes = 512 * 1024;
    private static readonly object Gate = new();
    private static string? _logPath;

    public static string LogFilePath
    {
        get
        {
            if (_logPath is not null)
                return _logPath;

            string dir;
            try
            {
                dir = Path.Combine(ApplicationData.Current.LocalFolder.Path, "logs");
            }
            catch
            {
                dir = Path.Combine(Path.GetTempPath(), "FocusGuard", "logs");
            }

            Directory.CreateDirectory(dir);
            _logPath = Path.Combine(dir, "focusguard.log");
            return _logPath;
        }
    }

    public static void Info(string message) => Write("INFO", message, null);
    public static void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);
    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            var sb = new StringBuilder()
                .Append(DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm:ss.fff zzz"))
                .Append(" [").Append(level).Append("] ")
                .AppendLine(message);

            if (ex is not null)
                sb.AppendLine(ex.ToString());

            lock (Gate)
            {
                var path = LogFilePath;
                if (File.Exists(path) && new FileInfo(path).Length > MaxLogBytes)
                {
                    var prev = Path.ChangeExtension(path, ".prev.log");
                    File.Move(path, prev, overwrite: true);
                }
                File.AppendAllText(path, sb.ToString(), Encoding.UTF8);
            }
        }
        catch
        {
            // Logging must never crash the application.
        }
    }
}
