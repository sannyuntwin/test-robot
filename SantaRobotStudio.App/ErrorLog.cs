using System.Globalization;
using System.IO;

namespace SantaRobotStudio.App;

/// <summary>
/// Error log for support and incident analysis (QA-01 runtime stability).
/// One file per day in %AppData%\SantaRobotStudio\logs, kept for 30 days.
/// Never throws: a failing log must not take the operator UI down with it.
/// </summary>
internal static class ErrorLog
{
    private static readonly object Gate = new();

    public static string Folder { get; } = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "SantaRobotStudio", "logs");

    public static void Write(string context, Exception? ex = null)
    {
        try
        {
            var now = DateTime.Now;
            var line = string.Create(CultureInfo.InvariantCulture,
                $"{now:yyyy-MM-dd HH:mm:ss.fff} [{Environment.UserName}] {context}");
            if (ex != null) line += Environment.NewLine + ex;
            lock (Gate)
            {
                Directory.CreateDirectory(Folder);
                File.AppendAllText(Path.Combine(Folder, string.Create(CultureInfo.InvariantCulture, $"errors-{now:yyyyMMdd}.log")),
                    line + Environment.NewLine);
            }
        }
        catch (Exception logFailure) when (logFailure is IOException or UnauthorizedAccessException)
        {
            // Logging is best effort.
        }
    }

    /// <summary>Deletes log files older than 30 days. Called once at start-up.</summary>
    public static void Prune()
    {
        try
        {
            if (!Directory.Exists(Folder)) return;
            foreach (var file in Directory.EnumerateFiles(Folder, "errors-*.log"))
                if (File.GetLastWriteTime(file) < DateTime.Now.AddDays(-30)) File.Delete(file);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException) { }
    }
}
