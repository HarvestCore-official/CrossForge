using CrossForge.Core.Interfaces;

namespace CrossForge.Infrastructure;

public sealed class FileAppLogger : IAppLogger
{
    private readonly Lock _lock = new();
    private readonly LinkedList<string> _recent = new();
    private const int MaxBufferedLines = 300;

    public string LogDirectory { get; }

    public FileAppLogger(string? logDirectory = null)
    {
        LogDirectory = string.IsNullOrWhiteSpace(logDirectory)
            ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "CrossForge", "logs")
            : logDirectory;
        Directory.CreateDirectory(LogDirectory);
    }

    public void Info(string category, string message) => Write("INFO", category, message, null);
    public void Warn(string category, string message) => Write("WARN", category, message, null);
    public void Error(string category, string message, Exception? exception = null) => Write("ERROR", category, message, exception);

    public IReadOnlyList<string> GetRecentLines(int maxCount = 200)
    {
        lock (_lock)
        {
            return _recent.TakeLast(Math.Max(1, maxCount)).ToList();
        }
    }

    private void Write(string level, string category, string message, Exception? ex)
    {
        var line = ex is null
            ? $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] [{level}] [{category}] {message}"
            : $"[{DateTimeOffset.Now:yyyy-MM-dd HH:mm:ss}] [{level}] [{category}] {message} | {ex.GetType().Name}: {ex.Message}";

        lock (_lock)
        {
            _recent.AddLast(line);
            while (_recent.Count > MaxBufferedLines)
            {
                _recent.RemoveFirst();
            }

            try
            {
                var path = Path.Combine(LogDirectory, $"crossforge-{DateTime.Now:yyyyMMdd}.log");
                File.AppendAllText(path, line + Environment.NewLine);
            }
            catch
            {
                // Avoid crashing application if log path is temporarily locked
            }
        }
    }
}
