using System.Collections.Generic;
using Rinsen.Gelf.Internal;

namespace Rinsen.Gelf
{
    internal class GelfPublisher : IGelfPublisher
    {
        private readonly IGelfPayloadQueue _gelfPayloadQueue;

        public GelfPublisher(IGelfPayloadQueue gelfPayloadQueue)
        {
            _gelfPayloadQueue = gelfPayloadQueue;
        }

        public long DroppedMessageCount => _gelfPayloadQueue.DroppedMessageCount;

        public void Send(string shortMessage, string? fullMessage, GelfLogLevel logLevel, Dictionary<string, object>? additionalFields)
        {
            var gelfPayload = new GelfPayload
            {
                ShortMessage = shortMessage,
                FullMessage = fullMessage,
                Level = logLevel,
                AdditionalFields = CopyAndSanitizeFields(additionalFields),
                Host = string.Empty
            };

            _gelfPayloadQueue.AddLog(gelfPayload);
        }

        /// <summary>
        /// Copies the caller supplied fields into a dictionary owned by the payload and sanitizes the names so they
        /// comply with the GELF specification. The caller's dictionary is never retained or mutated.
        /// </summary>
        private static Dictionary<string, object> CopyAndSanitizeFields(Dictionary<string, object>? additionalFields)
        {
            var result = new Dictionary<string, object>();

            if (additionalFields == null)
            {
                return result;
            }

            foreach (var field in additionalFields)
            {
                // Sanitize never throws, and first-write-wins keeps the behaviour predictable when two
                // names collapse onto the same sanitized key.
                result.TryAdd(GelfFieldNames.Sanitize(field.Key), field.Value);
            }

            return result;
        }
    }
}