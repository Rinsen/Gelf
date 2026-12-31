using System;
using System.IO;
using System.Net;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Rinsen.Gelf.Internal;
using Xunit;

namespace Rinsen.Gelf.Tests
{
    public class TcpGelfTransportTest : IAsyncLifetime
    {
        private TcpListener? _listener;
        private readonly CancellationTokenSource _cts = new();

        public ValueTask InitializeAsync()
        {
            _listener = new TcpListener(IPAddress.Loopback, 0);
            _listener.Start();
            return default;
        }

        public ValueTask DisposeAsync()
        {
            _cts.Cancel();
            _listener?.Stop();
            _cts.Dispose();
            return default;
        }

        private int Port => ((IPEndPoint?)_listener!.LocalEndpoint)!.Port;

        private GelfOptions Options(Action<GelfOptions>? configure = null)
        {
            var options = new GelfOptions
            {
                GelfServiceHostNameOrAddress = "127.0.0.1",
                GelfServicePort = Port,
                GelfTransport = GelfTransport.Tcp,
                TcpConnectTimeout = TimeSpan.FromSeconds(2)
            };

            configure?.Invoke(options);
            return options;
        }

        [Fact]
        public async Task WhenSending_ASingleNulDelimitedMessageArrives()
        {
            using var transport = new TcpGelfTransport(Options());
            using var cancellationTokenSource = new CancellationTokenSource(TimeSpan.FromSeconds(5));

            var payload = new GelfPayload
            {
                Host = "FakeHost",
                ShortMessage = "My short message",
                Level = GelfLogLevel.Error
            };

            var readTask = ReadOneMessageAsync(_listener!);
            await transport.Send(payload, cancellationTokenSource.Token);

            using var message = await readTask;
            Assert.Equal("My short message", message.RootElement.GetProperty("short_message").GetString());
            Assert.Equal("FakeHost", message.RootElement.GetProperty("host").GetString());
        }

        [Fact]
        public async Task WhenTheServerIsUnavailable_TheSendFailsAndTheNextOneReconnects()
        {
            // Reserve a free port, then release it so nothing is listening on it yet.
            var port = GetFreePort();
            var options = new GelfOptions
            {
                GelfServiceHostNameOrAddress = "127.0.0.1",
                GelfServicePort = port,
                GelfTransport = GelfTransport.Tcp,
                TcpConnectTimeout = TimeSpan.FromSeconds(2)
            };

            using var transport = new TcpGelfTransport(options);
            using var cancellationTokenSource = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            // Nothing is listening: the connect fails deterministically (connection refused) and the transport
            // must tear the connection down rather than caching a broken one.
            await Assert.ThrowsAnyAsync<Exception>(() => transport.Send(new GelfPayload { ShortMessage = "dropped" }, cancellationTokenSource.Token));

            // A server now listens on that port: the next send must reconnect transparently.
            using var listener = new TcpListener(IPAddress.Loopback, port);
            listener.Start();

            var readTask = ReadOneMessageAsync(listener);
            await transport.Send(new GelfPayload { ShortMessage = "reconnected" }, cancellationTokenSource.Token);

            using var message = await readTask;
            Assert.Equal("reconnected", message.RootElement.GetProperty("short_message").GetString());
        }

        [Fact]
        public async Task WhenTlsIsEnabled_TheHandshakeSucceedsAndTheMessageArrives()
        {
            using var certificate = CreateSelfSignedCertificate();

            var options = Options();
            options.UseTls = true;
            // Test-only: accept the self-signed certificate.
            options.RemoteCertificateValidationCallback = (_, _, _, _) => true;

            using var transport = new TcpGelfTransport(options);
            using var cancellationTokenSource = new CancellationTokenSource(TimeSpan.FromSeconds(10));

            var serverTask = ReadTlsMessageAsync(_listener!, certificate);
            await transport.Send(new GelfPayload { ShortMessage = "tls message" }, cancellationTokenSource.Token);

            using var message = await serverTask;
            Assert.Equal("tls message", message.RootElement.GetProperty("short_message").GetString());
        }

        private static int GetFreePort()
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            return port;
        }

        /// <summary>
        /// Accepts one client and reads a single NUL delimited GELF message.
        /// </summary>
        private async Task<JsonDocument> ReadOneMessageAsync(TcpListener listener)
        {
            using var client = await listener.AcceptTcpClientAsync().WaitAsync(_cts.Token);
            using var stream = client.GetStream();

            var json = await ReadNulDelimitedAsync(stream, _cts.Token);
            return JsonDocument.Parse(json);
        }

        private async Task<JsonDocument> ReadTlsMessageAsync(TcpListener listener, X509Certificate2 certificate)
        {
            using var client = await listener.AcceptTcpClientAsync().WaitAsync(_cts.Token);
            using var stream = client.GetStream();
            using var sslStream = new SslStream(stream, false);

            await sslStream.AuthenticateAsServerAsync(certificate);

            var json = await ReadNulDelimitedAsync(sslStream, _cts.Token);
            return JsonDocument.Parse(json);
        }

        private static async Task<string> ReadNulDelimitedAsync(Stream stream, CancellationToken cancellationToken)
        {
            using var buffer = new MemoryStream();
            var singleByte = new byte[1];

            while (true)
            {
                var read = await stream.ReadAsync(singleByte, 0, 1, cancellationToken);
                if (read == 0)
                {
                    throw new EndOfStreamException("Client disconnected before sending a NUL delimiter.");
                }

                if (singleByte[0] == 0)
                {
                    break;
                }

                buffer.WriteByte(singleByte[0]);
            }

            return Encoding.UTF8.GetString(buffer.ToArray());
        }

        private static X509Certificate2 CreateSelfSignedCertificate()
        {
            using var rsa = RSA.Create(2048);
            var request = new CertificateRequest("CN=127.0.0.1", rsa, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);

            request.CertificateExtensions.Add(new X509KeyUsageExtension(X509KeyUsageFlags.DigitalSignature | X509KeyUsageFlags.KeyEncipherment, false));
            request.CertificateExtensions.Add(new X509EnhancedKeyUsageExtension(new OidCollection { new("1.3.6.1.5.5.7.3.1") }, false));

            using var certificate = request.CreateSelfSigned(DateTimeOffset.UtcNow.AddDays(-1), DateTimeOffset.UtcNow.AddDays(1));

            // SChannel (used by SslStream on Windows) cannot use the ephemeral CNG key that CreateSelfSigned
            // produces for server authentication; the PFX round-trip yields a certificate with a persistent key.
            return X509CertificateLoader.LoadPkcs12(certificate.Export(X509ContentType.Pfx), (string?)null);
        }
    }
}