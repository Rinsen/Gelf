using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rinsen.Gelf.Internal;

namespace Rinsen.Gelf
{
    internal class GelfBackgroundService : BackgroundService
    {
        private const int FailureDelayMilliseconds = 20000;

        private readonly IGelfPayloadQueue _gelfPayloadQueue;
        private readonly IGelfTransport _gelfTransport;
        private readonly GelfOptions _gelfOptions;
        private readonly ILogger<GelfBackgroundService> _logger;

        public GelfBackgroundService(IGelfPayloadQueue gelfPayloadQueue,
            IGelfTransport gelfTransport,
            GelfOptions gelfOptions,
            ILogger<GelfBackgroundService> logger)
        {
            _gelfPayloadQueue = gelfPayloadQueue;
            _gelfTransport = gelfTransport;
            _gelfOptions = gelfOptions;
            _logger = logger;
        }

        protected override async Task ExecuteAsync(CancellationToken cancellationToken)
        {
            var gelfPayloads = new List<GelfPayload>(_gelfOptions.ProcessingBatchSize);
            var lastKnownDroppedCount = _gelfPayloadQueue.DroppedMessageCount;

            while (!cancellationToken.IsCancellationRequested)
            {
                try
                {
                    _gelfPayloadQueue.GetReportedGelfPayloads(gelfPayloads);

                    if (gelfPayloads.Count > 0)
                    {
                        foreach (var gelfPayload in gelfPayloads)
                        {
                            gelfPayload.Host = Environment.MachineName;
                            if (!string.IsNullOrEmpty(_gelfOptions.ApplicationName))
                            {
                                gelfPayload.AdditionalFields.TryAdd("_application_name", _gelfOptions.ApplicationName);
                            }

                            await _gelfTransport.Send(gelfPayload, cancellationToken).ConfigureAwait(false);
                        }

                        WarnIfMessagesWereDropped(ref lastKnownDroppedCount);
                    }
                    else
                    {
                        await Task.Delay(_gelfOptions.TimeToSleepBetweenBatches, cancellationToken).ConfigureAwait(false);
                    }
                }
                catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
                {
                    // Host is shutting down; exit quietly. Queued messages are dropped (fire-and-forget semantics).
                    break;
                }
                catch (Exception e)
                {
                    if (Debugger.IsAttached)
                    {
                        Debug.WriteLine($"{e.Message}, {e.StackTrace}");
                    }

                    LogSelfError(e);

                    await Task.Delay(FailureDelayMilliseconds, cancellationToken).ConfigureAwait(false);
                }
            }
        }

        /// <summary>
        /// Logs a library diagnostic without letting it flow back into the GELF queue, which would create a
        /// self-amplifying feedback loop while the collector is unreachable.
        /// </summary>
        private void LogSelfError(Exception exception)
        {
            using (GelfSelfLog.Suppress())
            {
                _logger.LogError(exception, "Failed to send GELF message");
            }
        }

        private void WarnIfMessagesWereDropped(ref long lastKnownDroppedCount)
        {
            var droppedMessageCount = _gelfPayloadQueue.DroppedMessageCount;

            if (droppedMessageCount > lastKnownDroppedCount)
            {
                lastKnownDroppedCount = droppedMessageCount;

                using (GelfSelfLog.Suppress())
                {
                    _logger.LogWarning("Dropped {DroppedMessageCount} GELF messages because the queue reached MaxQueueSize ({MaxQueueSize}).",
                        droppedMessageCount, _gelfOptions.MaxQueueSize);
                }
            }
        }
    }
}