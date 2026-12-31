using System;
using System.Linq;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Rinsen.Gelf;
using Rinsen.Gelf.Internal;

namespace Microsoft.Extensions.DependencyInjection
{
    /// <summary>
    /// DI registration for the Rinsen GELF logging pipeline.
    /// </summary>
    public static class GelfServiceCollectionExtensions
    {
        /// <summary>
        /// Adds the GELF logging pipeline: options, payload queue, raw publisher, the selected transport and the
        /// background service that drains the queue. Safe to call multiple times; later calls do not duplicate
        /// registrations.
        /// </summary>
        /// <param name="services">The <see cref="IServiceCollection"/> to add the service to.</param>
        /// <param name="configureOptions">Configures the <see cref="GelfOptions"/>. Validated eagerly so bad configuration fails at startup.</param>
        public static IServiceCollection AddRinsenGelf(this IServiceCollection services, Action<GelfOptions> configureOptions)
        {
            ArgumentNullException.ThrowIfNull(configureOptions);

            var gelfOptions = new GelfOptions();
            configureOptions(gelfOptions);
            gelfOptions.Validate();

            services.AddSingleton(gelfOptions);
            services.TryAddSingleton<IGelfPayloadQueue, GelfPayloadQueue>();
            services.TryAddSingleton<IGelfPublisher, GelfPublisher>();
            services.TryAddSingleton<IUdpClient, UdpClientWrapper>();

            // Only the transport selected by the options is ever constructed, so no unused sockets are created.
            services.TryAddSingleton<IGelfTransport>(serviceProvider =>
                gelfOptions.GelfTransport switch
                {
                    GelfTransport.Udp => new UdpGelfTransport(serviceProvider.GetRequiredService<IUdpClient>()),
                    GelfTransport.Tcp => new TcpGelfTransport(gelfOptions),
                    _ => throw new InvalidOperationException($"Unsupported GELF transport '{gelfOptions.GelfTransport}'.")
                });

            AddGelfBackgroundService(services);

            return services;
        }

        /// <summary>
        /// Adds the GELF logger provider to the logging factory so application logs routed through
        /// <see cref="ILogger{T}"/> are sent as GELF messages. Level filtering works as usual through
        /// <see cref="ILoggingBuilder"/> (SetMinimumLevel/AddFilter); the factory filters before the provider sees
        /// the message.
        /// </summary>
        /// <param name="loggingBuilder">The <see cref="ILoggingBuilder"/> to use.</param>
        public static ILoggingBuilder AddRinsenGelfLogger(this ILoggingBuilder loggingBuilder)
        {
            var services = loggingBuilder.Services;

            // Standalone use (without AddRinsenGelf) still needs a GelfOptions instance for the queue, and
            // consumers may want the raw publisher without the full pipeline.
            // TryAdd keeps an already configured options instance intact; if this runs first, a later
            // AddRinsenGelf registration wins because the last registration is used for single resolutions.
            services.TryAddSingleton(new GelfOptions());
            services.TryAddSingleton<IGelfPayloadQueue, GelfPayloadQueue>();
            services.TryAddSingleton<IGelfPublisher, GelfPublisher>();
            services.TryAddSingleton<ILoggerProvider, GelfLoggerProvider>();

            return loggingBuilder;
        }

        private static void AddGelfBackgroundService(IServiceCollection services)
        {
            // AddHostedService is not idempotent across repeated AddRinsenGelf calls, and its descriptor uses a
            // factory (no ImplementationType to check), so deduplicate with a marker registration instead.
            if (services.Any(descriptor => descriptor.ServiceType == typeof(GelfBackgroundServiceMarker)))
            {
                return;
            }

            services.AddSingleton<GelfBackgroundServiceMarker>();
            services.AddSingleton<GelfBackgroundService>();
            services.AddSingleton<IHostedService>(serviceProvider => serviceProvider.GetRequiredService<GelfBackgroundService>());
        }

        private sealed class GelfBackgroundServiceMarker
        {
        }
    }
}