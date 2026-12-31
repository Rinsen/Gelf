using System.Collections.Generic;

namespace Rinsen.Gelf
{
    public interface IGelfPublisher
    {
        /// <summary>
        /// Publishes a raw GELF message.
        /// </summary>
        /// <param name="shortMessage">The short message. Required by the GELF spec.</param>
        /// <param name="fullMessage">An optional long message, for example a backtrace.</param>
        /// <param name="logLevel">The syslog severity level.</param>
        /// <param name="additionalFields">
        /// Optional additional fields. Field names are sanitized to comply with the GELF specification (an
        /// underscore prefix and only word characters, dots and dashes). The supplied dictionary is copied, it is
        /// not retained or mutated.
        /// </param>
        void Send(string shortMessage, string? fullMessage, GelfLogLevel logLevel, Dictionary<string, object>? additionalFields);

        /// <summary>
        /// Number of messages that have been dropped because the in-memory queue reached
        /// <see cref="GelfOptions.MaxQueueSize"/>. Useful for detecting log loss under load.
        /// </summary>
        long DroppedMessageCount { get; }
    }
}