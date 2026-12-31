using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Threading;

namespace Rinsen.Gelf
{
    internal class GelfPayloadQueue : IGelfPayloadQueue
    {
        private readonly ConcurrentQueue<GelfPayload> _payloads = new();
        private readonly GelfOptions _gelfOptions;
        private long _queuedCount;
        private long _droppedMessageCount;

        public GelfPayloadQueue(GelfOptions gelfOptions)
        {
            _gelfOptions = gelfOptions;
        }

        public long DroppedMessageCount => Interlocked.Read(ref _droppedMessageCount);

        public void AddLog(GelfPayload gelfPayload)
        {
            // ConcurrentQueue<T>.Count is O(n); keep our own counter so the logging path stays O(1).
            // This is a soft limit: concurrent producers may briefly exceed it by a small margin.
            if (Interlocked.Read(ref _queuedCount) >= _gelfOptions.MaxQueueSize)
            {
                Interlocked.Increment(ref _droppedMessageCount);
                return;
            }

            if (!TryApplySensitiveDataFilter(gelfPayload))
            {
                // The configured filter threw; fail safe by dropping the message rather than sending
                // unredacted data or crashing the calling application.
                Interlocked.Increment(ref _droppedMessageCount);
                return;
            }

            _payloads.Enqueue(gelfPayload);
            Interlocked.Increment(ref _queuedCount);
        }

        public void GetReportedGelfPayloads(List<GelfPayload> payloads)
        {
            payloads.Clear();

            if (_payloads.IsEmpty)
            {
                return;
            }

            var maxCount = Math.Min(_gelfOptions.ProcessingBatchSize, Interlocked.Read(ref _queuedCount));

            for (var i = 0; i < maxCount; i++)
            {
                if (_payloads.TryDequeue(out var payload))
                {
                    payloads.Add(payload);
                    Interlocked.Decrement(ref _queuedCount);
                }
                else
                {
                    break;
                }
            }
        }

        private bool TryApplySensitiveDataFilter(GelfPayload gelfPayload)
        {
            var filter = _gelfOptions.SensitiveDataFilter;
            if (filter == null)
            {
                return true;
            }

            try
            {
                gelfPayload.ShortMessage = filter(gelfPayload.ShortMessage) ?? string.Empty;

                if (gelfPayload.FullMessage != null)
                {
                    gelfPayload.FullMessage = filter(gelfPayload.FullMessage);
                }

                // Replacing values of existing keys does not invalidate a Dictionary enumerator.
                foreach (var key in gelfPayload.AdditionalFields.Keys)
                {
                    if (gelfPayload.AdditionalFields[key] is string value)
                    {
                        gelfPayload.AdditionalFields[key] = filter(value) ?? string.Empty;
                    }
                }

                return true;
            }
            catch
            {
                return false;
            }
        }
    }
}