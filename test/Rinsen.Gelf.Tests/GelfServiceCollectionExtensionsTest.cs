using System;
using System.Collections.Generic;
using System.Linq;
using System.Net;
using System.Net.Sockets;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rinsen.Gelf.Internal;
using Xunit;

namespace Rinsen.Gelf.Tests
{
    public class GelfServiceCollectionExtensionsTest
    {
        private sealed class EndToEndCategory
        {
        }

        private static void ValidOptions(GelfOptions options)
        {
            options.GelfServiceHostNameOrAddress = "127.0.0.1";
            options.GelfServicePort = 12201;
            options.GelfTransport = GelfTransport.Udp;
        }

        [Fact]
        public void WhenAddRinsenGelfIsCalledTwice_NoServicesAreDuplicated()
        {
            var services = new ServiceCollection();

            services.AddRinsenGelf(ValidOptions);
            services.AddRinsenGelf(ValidOptions);

            Assert.Equal(1, services.Count(descriptor => descriptor.ServiceType == typeof(IHostedService)));
            Assert.Equal(1, services.Count(descriptor => descriptor.ServiceType == typeof(GelfBackgroundService)));
            Assert.Equal(1, services.Count(descriptor => descriptor.ServiceType == typeof(IGelfPublisher)));
            Assert.Equal(1, services.Count(descriptor => descriptor.ServiceType == typeof(IGelfPayloadQueue)));
            Assert.Equal(1, services.Count(descriptor => descriptor.ServiceType == typeof(IGelfTransport)));
        }

        [Fact]
        public void WhenOptionsAreInvalid_AddRinsenGelfThrowsAtRegistration()
        {
            var services = new ServiceCollection();

            // Port out of range and empty host name can never work; fail fast instead of at first send.
            Assert.Throws<InvalidOperationException>(() => services.AddRinsenGelf(options =>
            {
                options.GelfServicePort = 99999;
            }));
        }

        [Fact]
        public void WhenAddRinsenGelfLoggerIsUsedAlone_ThePipelineStillResolves()
        {
            var services = new ServiceCollection();

            services.AddLogging(logging => logging.AddRinsenGelfLogger());

            using var serviceProvider = services.BuildServiceProvider(validateScopes: true);

            Assert.NotNull(serviceProvider.GetRequiredService<IGelfPublisher>());
            Assert.NotNull(serviceProvider.GetRequiredService<ILogger<EndToEndCategory>>());
        }

        [Fact]
        public async Task EndToEnd_LogMessagesTravelThroughThePipelineToAnUdpCollector()
        {
            // Bind a collector on an ephemeral loopback port.
            using var collector = new UdpClient(new IPEndPoint(IPAddress.Loopback, 0));
            var port = ((IPEndPoint)collector.Client.LocalEndPoint!).Port;

            var services = new ServiceCollection();
            services.AddRinsenGelf(options =>
            {
                ValidOptions(options);
                options.GelfServicePort = port;
                options.ApplicationName = "TestApp";
                options.TimeToSleepBetweenBatches = TimeSpan.FromMilliseconds(50);
            });
            services.AddLogging(logging => logging.AddRinsenGelfLogger());

            using var serviceProvider = services.BuildServiceProvider();

            var publisher = serviceProvider.GetRequiredService<IGelfPublisher>();
            var logger = serviceProvider.GetRequiredService<ILogger<EndToEndCategory>>();

            // Start the background service manually (no full host needed).
            var backgroundService = serviceProvider.GetRequiredService<GelfBackgroundService>();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            await ((IHostedService)backgroundService).StartAsync(cts.Token);

            try
            {
                logger.LogInformation("Hello from {category}", "integration");
                publisher.Send("raw message", "full message", GelfLogLevel.Warning, new Dictionary<string, object>
                {
                    { "user field", "value" }
                });

                // Two separate datagrams travel over the wire; read both.
                using var receiveTimeout = new CancellationTokenSource(TimeSpan.FromSeconds(5));
                var first = await collector.ReceiveAsync(receiveTimeout.Token);
                var second = await collector.ReceiveAsync(receiveTimeout.Token);

                var messages = new[] { first, second }
                    .Select(result => JsonDocument.Parse(result.Buffer.ToArray()))
                    .ToList();

                try
                {
                    var shortMessages = messages.Select(m => m.RootElement.GetProperty("short_message").GetString()).ToList();

                    // Both messages carry the application name added by the background service.
                    Assert.All(messages, m => Assert.Equal("TestApp", GetFieldValue(m.RootElement, "_application_name")));
                    Assert.All(messages, m => Assert.Equal("1.1", m.RootElement.GetProperty("version").GetString()));

                    Assert.Contains("Hello from integration", shortMessages);
                    Assert.Contains("raw message", shortMessages);

                    // The raw publisher message carries the sanitized user field; the logger message does not.
                    var rawMessage = messages.First(m => m.RootElement.GetProperty("short_message").GetString() == "raw message");
                    Assert.Equal("value", GetFieldValue(rawMessage.RootElement, "_user_field"));

                    var logMessage = messages.First(m => m.RootElement.GetProperty("short_message").GetString() == "Hello from integration");
                    Assert.Equal("integration", GetFieldValue(logMessage.RootElement, "_state_category"));
                }
                finally
                {
                    foreach (var message in messages)
                    {
                        message.Dispose();
                    }
                }
            }
            finally
            {
                await ((IHostedService)backgroundService).StopAsync(CancellationToken.None);
            }
        }

        private static string? GetFieldValue(JsonElement root, string fieldName)
        {
            return root.TryGetProperty(fieldName, out var value) ? value.GetString() : null;
        }
    }
}