using System;
using System.Threading;

namespace Rinsen.Gelf.Internal
{
    /// <summary>
    /// Prevents the library's own diagnostic logging from being routed back into the GELF payload queue.
    /// </summary>
    /// <remarks>
    /// Without this, a failing transport makes <see cref="GelfBackgroundService"/> log an error, which enqueues
    /// another GELF message, which fails again — a self-amplifying feedback loop during a collector outage.
    /// The suppression is scoped to the current async flow via <see cref="AsyncLocal{T}"/>, so application
    /// logging on other flows is unaffected.
    /// </remarks>
    internal static class GelfSelfLog
    {
        private static readonly AsyncLocal<bool> _suppressed = new();

        public static bool IsSuppressed => _suppressed.Value;

        public static IDisposable Suppress()
        {
            var previous = _suppressed.Value;
            _suppressed.Value = true;
            return new SuppressionToken(previous);
        }

        private sealed class SuppressionToken : IDisposable
        {
            private readonly bool _previous;
            private bool _disposed;

            public SuppressionToken(bool previous)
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
                _suppressed.Value = _previous;
            }
        }
    }
}