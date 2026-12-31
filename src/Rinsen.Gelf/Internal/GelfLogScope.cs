using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;

namespace Rinsen.Gelf
{
    /// <summary>
    /// Ambient logging scope chain, flowed with the async context. Scopes pushed with
    /// <see cref="Microsoft.Extensions.Logging.ILogger.BeginScope{TState}"/> are attached to GELF messages
    /// logged while the scope is active.
    /// </summary>
    internal class GelfLogScope
    {
        private readonly string _name;
        private readonly object _state;
        private static readonly AsyncLocal<GelfLogScope?> _value = new();

        internal GelfLogScope(string name, object state)
        {
            _name = name;
            _state = state;
        }

        public GelfLogScope? Parent { get; private set; }

        public static GelfLogScope? Current
        {
            set => _value.Value = value;
            get => _value.Value;
        }

        public static IDisposable Push(string name, object state)
        {
            var previous = Current;

            Current = new GelfLogScope(name, state)
            {
                Parent = previous
            };

            return new DisposableScope(previous);
        }

        public IEnumerable<KeyValuePair<string, object>> GetScopeKeyValuePairs()
        {
            if (_state is IEnumerable<KeyValuePair<string, object>> stateProperties)
            {
                return stateProperties;
            }

            return Enumerable.Empty<KeyValuePair<string, object>>();
        }

        public override string? ToString()
        {
            return _state.ToString();
        }

        private sealed class DisposableScope : IDisposable
        {
            private readonly GelfLogScope? _previous;
            private bool _disposed;

            public DisposableScope(GelfLogScope? previous)
            {
                _previous = previous;
            }

            public void Dispose()
            {
                if (_disposed)
                {
                    return;
                }

                _disposed = true;

                // Restore the exact scope that was active before this one was pushed. Restoring the captured
                // reference (instead of walking Current.Parent) keeps the chain correct even if scopes are
                // disposed out of order or across async contexts.
                Current = _previous;
            }
        }
    }
}