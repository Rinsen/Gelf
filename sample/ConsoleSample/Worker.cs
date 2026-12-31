using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rinsen.Gelf;
using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace ConsoleSample
{
    public class Worker : BackgroundService
    {
        private readonly ILogger<Worker> _logger;
        private readonly IGelfPublisher _gelfPublisher;

        public Worker(ILogger<Worker> logger,
            IGelfPublisher gelfPublisher)
        {
            _logger = logger;
            _gelfPublisher = gelfPublisher;
        }

        protected override async Task ExecuteAsync(CancellationToken stoppingToken)
        {
            while (!stoppingToken.IsCancellationRequested)
            {
                // Structured values of any type are attached as additional fields.
                _logger.LogInformation("Worker running at: {time}", DateTimeOffset.UtcNow);

                _gelfPublisher.Send($"Hello from worker at: {DateTimeOffset.UtcNow}", null, GelfLogLevel.Error, null);

                var additionalFields = new Dictionary<string, object>
                {
                    { "_param0", new string('v', 4096) },
                    { "_param1", 42 }
                };

                // Messages larger than 8192 bytes are chunked automatically for UDP.
                _gelfPublisher.Send($"Hello from worker with huge message at: {DateTimeOffset.UtcNow}", null, GelfLogLevel.Error, additionalFields);

                await Task.Delay(30000, stoppingToken);
            }
        }
    }
}
