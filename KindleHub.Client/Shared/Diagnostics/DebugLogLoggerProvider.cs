using System;
using Microsoft.Extensions.Logging;

namespace KindleHub.Client.Diagnostics;

/// <summary>
/// Bridges Microsoft.Extensions.Logging into <see cref="DebugLog"/>. Every
/// view model and the API client already log through ILogger; this provider
/// mirrors those messages into the in-app debug console so the whole app's
/// diagnostics show up in one place without touching each call site.
/// </summary>
public sealed class DebugLogLoggerProvider : ILoggerProvider
{
    public ILogger CreateLogger(string categoryName) => new BridgeLogger(categoryName ?? "app");

    public void Dispose() { }

    private sealed class BridgeLogger(string category) : ILogger
    {
        public void Log<TState>(
            LogLevel logLevel, EventId eventId, TState state, Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            if (!IsEnabled(logLevel)) return;
            var message = formatter(state, exception);
            if (exception != null) message += " — " + exception.Message;
            DebugLog.Log(ToLevel(logLevel), category, message);
        }

        public bool IsEnabled(LogLevel logLevel) => logLevel != LogLevel.None;

        public IDisposable? BeginScope<TState>(TState state) where TState : notnull => null;

        private static DebugLogLevel ToLevel(LogLevel level) => level switch
        {
            LogLevel.Trace => DebugLogLevel.Trace,
            LogLevel.Debug => DebugLogLevel.Debug,
            LogLevel.Information => DebugLogLevel.Info,
            LogLevel.Warning => DebugLogLevel.Warning,
            LogLevel.Error or LogLevel.Critical => DebugLogLevel.Error,
            _ => DebugLogLevel.Info
        };
    }
}
