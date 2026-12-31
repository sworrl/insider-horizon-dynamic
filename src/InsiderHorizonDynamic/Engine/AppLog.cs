using System.IO;
using InsiderHorizonDynamic.Models;

namespace InsiderHorizonDynamic.Engine;

/// <summary>
/// Thread-safe rotating file logger and fire-and-forget async guard.
/// </summary>
public static class AppLog
{
    private const long MaxLogBytes = 512 * 1024;
    private static readonly Lock WriteLock = new();

    public static string LogPath => Path.Combine(AppSettings.DataDir, "app.log");

    public static void Info(string message) => Write("INFO", message, null);

    public static void Warn(string message, Exception? ex = null) => Write("WARN", message, ex);

    public static void Error(string message, Exception? ex = null) => Write("ERROR", message, ex);

    public static void FireAndForget(Task task, string context, Action<string>? onError = null)
    {
        ArgumentNullException.ThrowIfNull(task);
        _ = task.ContinueWith(
            t =>
            {
                Exception? ex = t.Exception?.GetBaseException();
                if (ex is OperationCanceledException)
                    return;
                Error($"Unhandled task failure in {context}", ex);
                onError?.Invoke($"{context} failed: {ex?.Message ?? "unknown error"}");
            },
            CancellationToken.None,
            TaskContinuationOptions.OnlyOnFaulted | TaskContinuationOptions.ExecuteSynchronously,
            TaskScheduler.Default);
    }

    private static void Write(string level, string message, Exception? ex)
    {
        try
        {
            lock (WriteLock)
            {
                Directory.CreateDirectory(AppSettings.DataDir);
                var info = new FileInfo(LogPath);
                if (info.Exists && info.Length > MaxLogBytes)
                {
                    string prev = LogPath + ".old";
                    File.Move(LogPath, prev, overwrite: true);
                }

                string line = ex is null
                    ? $"[{DateTimeOffset.Now:O}] [{level}] {message}{Environment.NewLine}"
                    : $"[{DateTimeOffset.Now:O}] [{level}] {message} | {ex.GetType().Name}: {ex.Message}{Environment.NewLine}";
                File.AppendAllText(LogPath, line);
            }
        }
        catch (Exception logEx) when (logEx is IOException or UnauthorizedAccessException)
        {
            // Logging must never crash the host process.
        }
    }
}
