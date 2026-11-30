using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace PerfumeFactory.Api.Infrastructure;

/// <summary>
/// Minimal daily log file (logs/oudia-yyyyMMdd.log under the app folder). Levels come from the "Logging" section
/// of appsettings like any other provider. Writing never throws: a logging problem must not break a request.
/// </summary>
[ProviderAlias("File")]
public sealed class FileLoggerProvider : ILoggerProvider
{
    private readonly string _dir;
    private readonly object _gate = new();
    private readonly ConcurrentDictionary<string, FileLogger> _loggers = new();

    public FileLoggerProvider(string directory) => _dir = directory;

    public ILogger CreateLogger(string categoryName) => _loggers.GetOrAdd(categoryName, n => new FileLogger(n, this));
    public void Dispose() { }

    internal void Write(string line)
    {
        try
        {
            lock (_gate)
            {
                Directory.CreateDirectory(_dir);
                File.AppendAllText(Path.Combine(_dir, $"oudia-{DateTime.UtcNow:yyyyMMdd}.log"), line + Environment.NewLine);
            }
        }
        catch { /* never break a request because of the log */ }
    }

    private sealed class FileLogger : ILogger
    {
        private readonly string _category;
        private readonly FileLoggerProvider _owner;
        public FileLogger(string category, FileLoggerProvider owner) { _category = category; _owner = owner; }

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;
        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var text = $"{DateTime.UtcNow:yyyy-MM-dd HH:mm:ss}Z [{logLevel}] {_category}: {formatter(state, exception)}";
            if (exception != null) text += Environment.NewLine + exception;
            _owner.Write(text);
        }
    }
}
