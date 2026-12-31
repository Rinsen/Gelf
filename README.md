GELF logging library for Microsoft.Extensions.Logging
=========================

A GELF (Graylog Extended Log Format) provider for `Microsoft.Extensions.Logging` with UDP and TCP transports.

- Maximum log message size for UDP is 8192 bytes per datagram. Larger messages are split into GELF chunks
  (maximum 128 chunks, i.e. roughly 1 MB). Messages that would exceed the chunk limit are dropped.
- Delivery is fire-and-forget: messages are queued in memory and sent by a background service. When the queue
  is full (`MaxQueueSize`) or the collector is unreachable, messages are dropped. `IGelfPublisher.DroppedMessageCount`
  exposes how many messages have been dropped due to queue overflow.

Integrate into Microsoft.Extensions.Logging
------------

```csharp
public void ConfigureServices(IServiceCollection services)
{
    services.AddRinsenGelf(options =>
    {
        options.GelfServiceHostNameOrAddress = "server.hostname";
        options.GelfServicePort = 12201;                 // conventional Graylog GELF UDP port
        options.GelfTransport = GelfTransport.Udp;       // or GelfTransport.Tcp (port 12202)
        options.ApplicationName = "MyApplicationName";
    });

    services.AddLogging(logging =>
    {
        logging.AddRinsenGelfLogger();
        logging.SetMinimumLevel(LogLevel.Information);    // standard factory filtering applies
    });
}
```

Options
------------

| Option | Default | Description |
| --- | --- | --- |
| `MaxQueueSize` | 2000 | Maximum number of messages held in memory. Messages beyond this are dropped and counted by `IGelfPublisher.DroppedMessageCount`. |
| `ProcessingBatchSize` | 200 | How many messages the background service dequeues per loop iteration. |
| `TimeToSleepBetweenBatches` | 5 seconds | How long the background service sleeps when the queue is empty. |
| `GelfServiceHostNameOrAddress` | (empty) | Host name or IP address of the GELF collector. Required. |
| `GelfServicePort` | 0 | Port of the GELF collector. Required. |
| `GelfTransport` | `Udp` | `Udp` or `Tcp`. |
| `ApplicationName` | (empty) | When set, added to every message as the `_application_name` field. |
| `TcpConnectTimeout` | 10 seconds | Connect timeout for the TCP transport. |
| `UseTls` | false | Wrap the TCP connection in TLS (`SslStream`). UDP is always plain — protect it at the network level. |
| `RemoteCertificateValidationCallback` | null | Optional override for TCP TLS server certificate validation. Leaving this null uses the default system validation, which is the secure choice. |
| `SensitiveDataFilter` | null | Optional `Func<string, string>` applied to every outgoing string (short message, full message, string additional fields) before serialization, e.g. to scrub secrets or personal data. If the filter throws, the message is dropped rather than sent unredacted. |

Options are validated at registration time; invalid configuration fails fast at startup.

Transports
------------

**UDP** — fire-and-forget datagrams. Fast and connectionless, but the collector may miss messages and the
content travels in the clear. Messages larger than 8192 bytes are chunked per the GELF chunk format
(magic bytes `0x1e 0x0f`, 8-byte message id, sequence number, sequence count) and reassembled by the collector.

**TCP** — NUL-delimited GELF messages with automatic reconnection: if the connection breaks the failed send
throws, the connection is torn down and the next send reconnects. Supports optional TLS via `UseTls`. When
connecting to a host by IP address, the server certificate must contain a matching IP SAN or you must supply
a `RemoteCertificateValidationCallback`.

Security notes
------------

- **Confidentiality**: logs frequently contain sensitive data (exception messages, stack traces, request data).
  UDP and plain TCP send it unencrypted — use `UseTls` for TCP and/or restrict UDP with network controls
  (firewall, VPN). Consider `SensitiveDataFilter` to scrub secrets before they leave the process.
- **Integrity/authenticity**: anything that can reach the GELF port can inject messages (log forging). Rely on
  network-level access control; GELF itself has no authentication.
- **Field names**: additional field names supplied through `IGelfPublisher.Send` are sanitized to comply with
  the GELF specification (`^[\w\.\-]*$`, underscore prefix). The supplied dictionary is copied, never mutated.
- **Self-logging feedback loop**: the library's own diagnostic messages are prevented from re-entering the GELF
  queue, so a collector outage cannot amplify into a loop.

Raw publish
-----------

It is also possible to publish raw messages coming via an API for example. Inject the following interface to the
class that should publish logs:

```csharp
public interface IGelfPublisher
{
    void Send(string shortMessage, string? fullMessage, GelfLogLevel logLevel, Dictionary<string, object>? additionalFields);
    long DroppedMessageCount { get; }
}
```

Additional field names are sanitized (underscore prefix, only word characters, dots and dashes). The dictionary
is copied, so the caller can reuse or mutate it freely.

BackgroundService example
------------

```csharp
public class Worker : BackgroundService
{
    private readonly ILogger<Worker> _logger;
    private readonly IGelfPublisher _gelfPublisher;

    public Worker(ILogger<Worker> logger, IGelfPublisher gelfPublisher)
    {
        _logger = logger;
        _gelfPublisher = gelfPublisher;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        while (!stoppingToken.IsCancellationRequested)
        {
            _logger.LogInformation("Worker running at: {time}", DateTimeOffset.UtcNow);

            _gelfPublisher.Send($"Hello from worker at: {DateTimeOffset.UtcNow}", null, GelfLogLevel.Error, null);

            await Task.Delay(100, stoppingToken);
        }
    }
}
```
