using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Threading;

namespace MidFD.Services;

/// <summary>Opt-in timing for the Browser item menu measurement harness and diagnosis.</summary>
internal static class BrowserResponseDiagnostics
{
    internal const string EnableEnvironmentVariable = "MIDFD_BROWSER_RESPONSE_DIAGNOSTICS";

    private static readonly bool EnabledValue = string.Equals(
        Environment.GetEnvironmentVariable(EnableEnvironmentVariable),
        "1",
        StringComparison.Ordinal);
    private static readonly AsyncLocal<OperationScope?> Current = new();
    private static readonly OperationScope DisabledOperation = new();
    private static readonly OperationScope.Measurement DisabledMeasurement = new();

    internal static bool IsEnabled => EnabledValue;

    internal static OperationScope Begin(string route, string? path = null, string? details = null)
    {
        return EnabledValue
            ? new OperationScope(Current.Value, route, path, details)
            : DisabledOperation;
    }

    internal static IDisposable Measure(string name) =>
        EnabledValue ? Current.Value?.StartMeasurement(name) ?? DisabledMeasurement : DisabledMeasurement;

    internal static void AddTagCurrent(string name, string? value)
    {
        if (EnabledValue)
        {
            Current.Value?.AddTag(name, value);
        }
    }

    internal static void CompleteCurrentBeforeBlockingCall(string outcome)
    {
        if (EnabledValue)
        {
            Current.Value?.CompleteBeforeBlockingCall(outcome);
        }
    }

    private static string Safe(string? value) => (value ?? string.Empty)
        .Replace('\r', ' ')
        .Replace('\n', ' ')
        .Replace("'", "\\'", StringComparison.Ordinal);

    internal sealed class OperationScope : IDisposable
    {
        private readonly OperationScope? _previous;
        private readonly long _startedAt;
        private readonly StringBuilder _values = new();
        private readonly bool _enabled;
        private bool _finished;

        internal OperationScope()
        {
            _enabled = false;
        }

        internal OperationScope(OperationScope? previous, string route, string? path, string? details)
        {
            _previous = previous;
            _enabled = true;
            Id = Guid.NewGuid();
            Route = route;
            _startedAt = Stopwatch.GetTimestamp();
            AddTag("path", path);
            AddTag("details", details);
            Current.Value = this;
        }

        private Guid Id { get; }

        private string Route { get; } = string.Empty;

        internal Measurement StartMeasurement(string name) =>
            _enabled && !_finished ? new Measurement(this, name) : DisabledMeasurement;

        internal void AddTag(string name, string? value)
        {
            if (!_enabled || _finished || string.IsNullOrWhiteSpace(value))
            {
                return;
            }

            if (_values.Length > 0)
            {
                _values.Append(' ');
            }

            _values.Append(name)
                .Append("='")
                .Append(Safe(value))
                .Append('\'');
        }

        internal void CompleteBeforeBlockingCall(string outcome)
        {
            if (!_enabled || _finished)
            {
                return;
            }

            AddTag("ready", outcome);
            Finish("readyMs");
        }

        private void AddMeasurement(string name, double elapsedMilliseconds)
        {
            if (!_enabled || _finished)
            {
                return;
            }

            if (_values.Length > 0)
            {
                _values.Append(' ');
            }

            _values.Append(name)
                .Append("Ms=")
                .Append(elapsedMilliseconds.ToString("F3", CultureInfo.InvariantCulture));
        }

        private void Finish(string totalLabel)
        {
            if (!_enabled || _finished)
            {
                return;
            }

            _finished = true;
            double elapsed = Stopwatch.GetElapsedTime(_startedAt).TotalMilliseconds;
            LogService.DiagnosticInfo(
                $"[BrowserResponsePerf] op={Id} route={Safe(Route)} {totalLabel}=" +
                $"{elapsed.ToString("F1", CultureInfo.InvariantCulture)} {_values}");

            if (ReferenceEquals(Current.Value, this))
            {
                Current.Value = _previous;
            }
        }

        public void Dispose() => Finish("totalMs");

        internal sealed class Measurement : IDisposable
        {
            private readonly OperationScope? _operation;
            private readonly string _name;
            private readonly long _startedAt;
            private bool _disposed;

            internal Measurement()
            {
                _name = string.Empty;
            }

            internal Measurement(OperationScope operation, string name)
            {
                _operation = operation;
                _name = name;
                _startedAt = Stopwatch.GetTimestamp();
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;
                if (_operation is not null)
                {
                    _operation.AddMeasurement(_name, Stopwatch.GetElapsedTime(_startedAt).TotalMilliseconds);
                }
            }
        }
    }
}
