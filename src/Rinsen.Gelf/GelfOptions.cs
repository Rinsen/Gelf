using System;

namespace Rinsen.Gelf
{
    public class GelfOptions
    {
        /// <summary>
        /// Max queue size that will be allowed in memory. If this is reached no more messages will be appended
        /// until the background service has drained some. Messages dropped because of this are counted in
        /// <see cref="IGelfPublisher.DroppedMessageCount"/>.
        /// <p>Default is 2000.</p>
        /// </summary>
        public int MaxQueueSize { get; set; } = 2000;

        /// <summary>
        /// Processing batch size in each background service loop.
        /// <p>Default is 200.</p>
        /// </summary>
        public int ProcessingBatchSize { get; set; } = 200;

        /// <summary>
        /// Time the background service loop will sleep if there are no more batches to process. If there is another
        /// batch that will be processed immediately.
        /// <p>Default 5 seconds</p>
        /// </summary>
        public TimeSpan TimeToSleepBetweenBatches { get; set; } = new TimeSpan(0, 0, 5);

        /// <summary>
        /// Service host name or ip address to use when connecting to gelf log service.
        /// </summary>
        public string GelfServiceHostNameOrAddress { get; set; } = string.Empty;

        /// <summary>
        /// Port to use when connecting to gelf log service.
        /// </summary>
        public int GelfServicePort { get; set; }

        /// <summary>
        /// Gelf transport type to use. Default is UDP.
        /// </summary>
        public GelfTransport GelfTransport { get; set; }

        /// <summary>
        /// Application name that will be added to all log instances.
        /// </summary>
        public string ApplicationName { get; set; } = string.Empty;

        /// <summary>
        /// Time to wait while connecting the TCP transport before giving up. A connect that exceeds this
        /// is treated as a failed send and the connection is reset so the next send retries.
        /// <p>Default is 10 seconds.</p>
        /// </summary>
        public TimeSpan TcpConnectTimeout { get; set; } = TimeSpan.FromSeconds(10);

        /// <summary>
        /// When true the TCP transport wraps the connection in <see cref="System.Security.Authentication.SslStream"/>
        /// (TLS). Has no effect for the UDP transport. Default is false (plain TCP).
        /// </summary>
        public bool UseTls { get; set; }

        /// <summary>
        /// Optional callback used to validate the server certificate when <see cref="UseTls"/> is true.
        /// When null the default system validation is used. Replacing the default validation removes the
        /// protection against man-in-the-middle attacks and should only be done when the server identity is
        /// established by other means (for example a pinned key or a private network you control).
        /// </summary>
        public System.Net.Security.RemoteCertificateValidationCallback? RemoteCertificateValidationCallback { get; set; }

        /// <summary>
        /// Optional redaction hook applied to every outgoing string (short message, full message and string
        /// additional field values) before it is serialized. Use it to strip secrets such as tokens, connection
        /// strings or personal data before they leave the process. Return the value to send, or null/empty to drop it.
        /// </summary>
        public Func<string, string>? SensitiveDataFilter { get; set; }

        /// <summary>
        /// Validates the options and throws <see cref="InvalidOperationException"/> when the configuration cannot
        /// possibly work. Called during service registration so misconfiguration fails fast at startup.
        /// </summary>
        public void Validate()
        {
            if (MaxQueueSize <= 0)
            {
                throw new InvalidOperationException($"{nameof(MaxQueueSize)} must be greater than 0.");
            }

            if (ProcessingBatchSize <= 0)
            {
                throw new InvalidOperationException($"{nameof(ProcessingBatchSize)} must be greater than 0.");
            }

            if (TimeToSleepBetweenBatches < TimeSpan.Zero)
            {
                throw new InvalidOperationException($"{nameof(TimeToSleepBetweenBatches)} cannot be negative.");
            }

            if (GelfServicePort is < 0 or > 65535)
            {
                throw new InvalidOperationException($"{nameof(GelfServicePort)} must be between 0 and 65535.");
            }

            if (string.IsNullOrWhiteSpace(GelfServiceHostNameOrAddress))
            {
                throw new InvalidOperationException($"{nameof(GelfServiceHostNameOrAddress)} must be set.");
            }

            if (TcpConnectTimeout <= TimeSpan.Zero)
            {
                throw new InvalidOperationException($"{nameof(TcpConnectTimeout)} must be greater than zero.");
            }
        }
    }

    public enum GelfTransport
    {
        Udp = 0,
        Tcp = 1,
    }
}