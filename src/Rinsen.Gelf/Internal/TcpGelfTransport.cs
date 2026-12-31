using System;
using System.IO;
using System.Net.Security;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using System.Threading.Tasks;

namespace Rinsen.Gelf.Internal
{
    /// <summary>
    /// GELF over TCP. Messages are NUL delimited as required by the Graylog GELF TCP input.
    /// </summary>
    /// <remarks>
    /// The transport is connection aware: if the connection breaks (collector restart, idle timeout, network
    /// blip) the failed send throws and the connection is torn down, so the next send reconnects. The caller
    /// (the background service) paces the retries. Sends are serialized so messages can never interleave on
    /// the wire.
    /// </remarks>
    internal sealed class TcpGelfTransport : IGelfTransport, IDisposable
    {
        private readonly GelfOptions _gelfOptions;
        private readonly SemaphoreSlim _sendLock = new(1, 1);

        private TcpClient? _tcpClient;
        private Stream? _stream;
        private volatile bool _disposed;

        public GelfTransport TransportType => GelfTransport.Tcp;

        public TcpGelfTransport(GelfOptions gelfOptions)
        {
            _gelfOptions = gelfOptions;
        }

        public async Task Send(GelfPayload gelfPayload, CancellationToken stoppingToken)
        {
            ObjectDisposedException.ThrowIf(_disposed, this);

            await _sendLock.WaitAsync(stoppingToken).ConfigureAwait(false);
            try
            {
                var serializedPayload = GelfPayloadSerializer.Serialize(gelfPayload);
                var message = Encoding.UTF8.GetBytes(serializedPayload);

                // GELF over TCP is NUL delimited; send payload and delimiter as a single write.
                var sendBuffer = new byte[message.Length + 1];
                Buffer.BlockCopy(message, 0, sendBuffer, 0, message.Length);
                sendBuffer[sendBuffer.Length - 1] = 0;

                try
                {
                    var stream = await GetOrConnectStreamAsync(stoppingToken).ConfigureAwait(false);

                    await stream.WriteAsync(sendBuffer, stoppingToken).ConfigureAwait(false);
                    await stream.FlushAsync(stoppingToken).ConfigureAwait(false);
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    // The connection is broken; tear it down so the next send reconnects.
                    ResetConnection();
                    throw;
                }
            }
            finally
            {
                _sendLock.Release();
            }
        }

        private async Task<Stream> GetOrConnectStreamAsync(CancellationToken stoppingToken)
        {
            var existingStream = _stream;
            if (existingStream != null)
            {
                return existingStream;
            }

            var tcpClient = new TcpClient();
            try
            {
                using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(stoppingToken);
                timeoutCts.CancelAfter(_gelfOptions.TcpConnectTimeout);

                // The string overload performs DNS resolution and works for both host names and IP literals.
                await tcpClient.ConnectAsync(_gelfOptions.GelfServiceHostNameOrAddress, _gelfOptions.GelfServicePort, timeoutCts.Token).ConfigureAwait(false);

                Stream stream = tcpClient.GetStream();

                if (_gelfOptions.UseTls)
                {
                    var sslStream = new SslStream(stream, leaveInnerStreamOpen: false, _gelfOptions.RemoteCertificateValidationCallback);

                    await sslStream.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
                    {
                        // Used for SNI and for validating the server certificate against the configured host.
                        TargetHost = _gelfOptions.GelfServiceHostNameOrAddress
                    }).ConfigureAwait(false);

                    stream = sslStream;
                }

                _tcpClient = tcpClient;
                _stream = stream;

                return stream;
            }
            catch
            {
                tcpClient.Dispose();
                throw;
            }
        }

        private void ResetConnection()
        {
            var stream = Interlocked.Exchange(ref _stream, null);
            var tcpClient = Interlocked.Exchange(ref _tcpClient, null);

            try
            {
                stream?.Dispose();
            }
            catch (ObjectDisposedException)
            {
                // Already gone.
            }

            tcpClient?.Dispose();
        }

        public void Dispose()
        {
            if (_disposed)
            {
                return;
            }

            _disposed = true;
            ResetConnection();
            _sendLock.Dispose();
        }
    }
}