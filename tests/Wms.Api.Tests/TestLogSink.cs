using System.Collections.Concurrent;
using Microsoft.Extensions.Logging;

namespace Wms.Api.Tests;

/// <summary>
/// 测试专用日志收集器。
///
/// 用静态 provider + 线程安全队列，测试前后各取一次快照做差；
/// 不清空全局队列，避免并行用例互相踩（虽然本程序集已禁用并行，仍按可并行设计）。
/// </summary>
internal static class TestLogSink
{
    private static readonly ConcurrentQueue<CapturedLog> Entries = new();
    private static readonly AsyncLocal<ScopeNode?> CurrentScope = new();

    public static ILoggerProvider Provider { get; } = new SinkProvider();

    public static IReadOnlyList<CapturedLog> Snapshot() => Entries.ToArray();

    public sealed record CapturedLog(
        string Category,
        LogLevel Level,
        string Message,
        IReadOnlyDictionary<string, object> Scope);

    private sealed class SinkProvider : ILoggerProvider
    {
        public ILogger CreateLogger(string categoryName) => new SinkLogger(categoryName);

        public void Dispose()
        {
        }
    }

    private sealed class SinkLogger(string category) : ILogger
    {
        public IDisposable BeginScope<TState>(TState state) where TState : notnull
        {
            var previous = CurrentScope.Value;
            CurrentScope.Value = new ScopeNode(previous, state);
            return new ScopeDisposer(previous);
        }

        public bool IsEnabled(LogLevel logLevel) => true;

        public void Log<TState>(
            LogLevel logLevel,
            EventId eventId,
            TState state,
            Exception? exception,
            Func<TState, Exception?, string> formatter)
        {
            var scopeValues = new Dictionary<string, object>();

            for (var node = CurrentScope.Value; node is not null; node = node.Parent)
            {
                if (node.State is not IEnumerable<KeyValuePair<string, object>> pairs)
                {
                    continue;
                }

                foreach (var pair in pairs)
                {
                    scopeValues.TryAdd(pair.Key, pair.Value);
                }
            }

            Entries.Enqueue(new CapturedLog(
                category,
                logLevel,
                formatter(state, exception),
                scopeValues));
        }
    }

    private sealed class ScopeNode(ScopeNode? parent, object state)
    {
        public ScopeNode? Parent { get; } = parent;

        public object State { get; } = state;
    }

    private sealed class ScopeDisposer(ScopeNode? previous) : IDisposable
    {
        public void Dispose() => CurrentScope.Value = previous;
    }
}
