using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace ConsoleSample
{
    internal class Program
    {
        public static void Main(string[] args)
        {
            CreateHostBuilder(args).Build().Run();
        }

        public static IHostBuilder CreateHostBuilder(string[] args) =>
            Host.CreateDefaultBuilder(args)
                .ConfigureServices((hostContext, services) =>
                {
                    services.AddRinsenGelf(options =>
                    {
                        options.GelfServiceHostNameOrAddress = "graylog.rinsen.se";
                        // 12201 is the conventional Graylog GELF UDP port (12202 is the TCP port).
                        options.GelfServicePort = 12201;
                        options.GelfTransport = Rinsen.Gelf.GelfTransport.Udp;
                        options.ApplicationName = "ConsoleSample";

                        // Optional: strip secrets before messages leave the process.
                        // options.SensitiveDataFilter = value => value.Replace("secret", "***");
                    });

                    services.AddHostedService<Worker>();

                    services.AddLogging(options =>
                    {
                        options.AddRinsenGelfLogger();

                        // Level filtering is applied by the logging factory before the GELF provider sees
                        // anything, exactly like with any other provider.
                        options.SetMinimumLevel(LogLevel.Information);
                    });
                });
    }
}
