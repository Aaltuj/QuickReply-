using System;
using System.Diagnostics;
using System.IO;
using Windows.Storage;

namespace WriteMessageLLM.Diagnostics;

internal sealed partial class AppLogger
{
    private static readonly object WriteLock = new();

    public static AppLogger Instance { get; } = new();

    public string LogDirectory { get; }

    private AppLogger()
    {
        LogDirectory = Path.Combine(ApplicationData.Current.LocalFolder.Path, "Logs");
        DeleteExpiredLogs();
    }

    public IDisposable BeginOperation(string operation, string details)
    {
        Write("INFO", $"{operation} started. {details}");
        return new TimedOperation(this, operation);
    }

    public void Info(string message) => Write("INFO", message);

    public void Error(string message, Exception exception)
    {
        Write(
            "ERROR",
            $"{message} Exception={exception.GetType().Name}: {exception.Message}{Environment.NewLine}{exception.StackTrace}");
    }

    private void Write(string level, string message)
    {
        try
        {
            lock (WriteLock)
            {
                Directory.CreateDirectory(LogDirectory);
                string logPath = Path.Combine(
                    LogDirectory,
                    $"WriteMessageLLM-{DateTimeOffset.Now:yyyy-MM-dd}.log");
                File.AppendAllText(
                    logPath,
                    $"{DateTimeOffset.Now:O} [{level}] {message}{Environment.NewLine}");
            }
        }
        catch
        {
            // Logging must never prevent the extension from working.
        }
    }

    private void DeleteExpiredLogs()
    {
        try
        {
            if (!Directory.Exists(LogDirectory))
            {
                return;
            }

            DateTime cutoff = DateTime.UtcNow.AddDays(-7);
            foreach (string path in Directory.EnumerateFiles(
                LogDirectory,
                "WriteMessageLLM-*.log",
                SearchOption.TopDirectoryOnly))
            {
                if (File.GetLastWriteTimeUtc(path) < cutoff)
                {
                    File.Delete(path);
                }
            }
        }
        catch
        {
            // Retention cleanup is best-effort.
        }
    }

    private sealed partial class TimedOperation : IDisposable
    {
        private readonly AppLogger _logger;
        private readonly string _operation;
        private readonly Stopwatch _stopwatch = Stopwatch.StartNew();
        private bool _disposed;

        public TimedOperation(AppLogger logger, string operation)
        {
            _logger = logger;
            _operation = operation;
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            _stopwatch.Stop();
            _logger.Info($"{_operation} finished in {_stopwatch.ElapsedMilliseconds} ms.");
        }
    }
}
