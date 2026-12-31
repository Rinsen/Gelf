using System;
using System.Collections.Generic;
using System.Globalization;
using Microsoft.Extensions.Logging;
using Rinsen.Gelf.Internal;

namespace Rinsen.Gelf
{
    internal class GelfLogger : ILogger
    {
        /// <summary>
        /// Guard against pathological (or maliciously constructed) exception chains with very deep or cyclic
        /// inner exception graphs.
        /// </summary>
        private const int MaxExceptionDepth = 16;

        private readonly string _categoryName;
        private readonly IGelfPayloadQueue _gelfPayloadQueue;

        public GelfLogger(string categoryName, IGelfPayloadQueue gelfPayloadQueue)
        {
            _categoryName = categoryName;
            _gelfPayloadQueue = gelfPayloadQueue;
        }

        /// <inheritdoc/>
        public bool IsEnabled(LogLevel logLevel)
        {
            // Level filtering (SetMinimumLevel/AddFilter) is applied by the ILoggerFactory before this
            // logger is called, so anything that reaches here has already passed the configured filters.
            return logLevel != LogLevel.None;
        }

        /// <inheritdoc/>
        public void Log<TState>(LogLevel logLevel, EventId eventId, TState state, Exception? exception, Func<TState, Exception?, string> formatter)
        {
            // Never route the library's own diagnostics back into the GELF queue (feedback loop).
            if (GelfSelfLog.IsSuppressed)
            {
                return;
            }

            var gelfPayload = new GelfPayload
            {
                ShortMessage = formatter(state, exception),
                Level = GetGelfLogLevel(logLevel)
            };

            gelfPayload.AdditionalFields.Add("_stringLevel", logLevel.ToString());
            gelfPayload.AdditionalFields.Add("_category", _categoryName);

            AddEventInformation(eventId, gelfPayload);
            AddStateInformation(state, gelfPayload);
            AddScopeInformation(gelfPayload);
            AddExceptionInformation(exception, gelfPayload);

            _gelfPayloadQueue.AddLog(gelfPayload);
        }

        private static void AddScopeInformation(GelfPayload gelfPayload)
        {
            var current = GelfLogScope.Current;
            while (current != null)
            {
                foreach (var keyValue in current.GetScopeKeyValuePairs())
                {
                    var value = ConvertStateValue(keyValue.Value);
                    if (value != null)
                    {
                        gelfPayload.AdditionalFields.TryAdd(GelfFieldNames.Sanitize("_scope_" + keyValue.Key), value);
                    }
                }

                current = current.Parent;
            }
        }

        private static void AddStateInformation<TState>(TState state, GelfPayload gelfPayload)
        {
            if (state is IEnumerable<KeyValuePair<string, object?>> keyValuePairs)
            {
                foreach (var keyValue in keyValuePairs)
                {
                    var value = ConvertStateValue(keyValue.Value);
                    if (value != null)
                    {
                        gelfPayload.AdditionalFields.TryAdd(GelfFieldNames.Sanitize("_state_" + keyValue.Key), value);
                    }
                }
            }
        }

        /// <summary>
        /// Converts a structured log value to something that can be stored as an additional field. Strings are kept
        /// as-is; everything else is converted with the invariant culture so numbers and dates are deterministic
        /// regardless of the host's culture settings.
        /// </summary>
        private static object? ConvertStateValue(object? value)
        {
            return value switch
            {
                null => null,
                string _ => value,
                IFormattable formattable => formattable.ToString(null, CultureInfo.InvariantCulture),
                _ => value.ToString()
            };
        }

        private static void AddEventInformation(EventId eventId, GelfPayload gelfPayload)
        {
            if (eventId.Id != 0)
            {
                gelfPayload.AdditionalFields.Add("_event_id", eventId.Id);
                if (!string.IsNullOrEmpty(eventId.Name))
                {
                    gelfPayload.AdditionalFields.Add("_event_name", eventId.Name);
                }
            }
        }

        private static void AddExceptionInformation(Exception? exception, GelfPayload gelfPayload)
        {
            var current = exception;
            var depth = 0;

            while (current != null && depth < MaxExceptionDepth)
            {
                gelfPayload.AdditionalFields.TryAdd($"_Exception_Message_{depth}", current.Message);

                if (current.StackTrace is string stackTrace)
                {
                    gelfPayload.AdditionalFields.TryAdd($"_Exception_StackTrace_{depth}", stackTrace);
                }

                current = current.InnerException;
                depth++;
            }
        }

        private static GelfLogLevel GetGelfLogLevel(LogLevel logLevel)
        {
            return logLevel switch
            {
                // LogLevel.None is filtered out by the factory before Log is called; if a caller forces one
                // through anyway, treat it as the least severe level instead of throwing on the logging path.
                LogLevel.None or LogLevel.Trace or LogLevel.Debug => GelfLogLevel.Debug,
                LogLevel.Information => GelfLogLevel.Information,
                LogLevel.Warning => GelfLogLevel.Warning,
                LogLevel.Error => GelfLogLevel.Error,
                LogLevel.Critical => GelfLogLevel.Critical,
                _ => throw new NotSupportedException($"Unsupported log level '{logLevel}'.")
            };
        }

        /// <inheritdoc/>
        public IDisposable? BeginScope<TState>(TState state) where TState : notnull
        {
            return GelfLogScope.Push(_categoryName, state);
        }
    }
}