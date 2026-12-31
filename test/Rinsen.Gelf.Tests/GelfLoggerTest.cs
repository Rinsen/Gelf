using System;
using System.Collections.Generic;
using System.Text.Json;
using Microsoft.Extensions.Logging;
using Rinsen.Gelf.Internal;
using Xunit;

namespace Rinsen.Gelf.Tests
{
    public class GelfLoggerTest
    {
        private readonly GelfPayloadQueue _queue = new GelfPayloadQueue(new GelfOptions { MaxQueueSize = 1000, ProcessingBatchSize = 100 });

        private ILogger CreateLogger(LogLevel minimumLevel = LogLevel.Trace)
        {
            return LoggerFactory.Create(builder =>
            {
                builder.SetMinimumLevel(minimumLevel);
                builder.AddProvider(new GelfLoggerProvider(_queue));
            }).CreateLogger("TestCategory");
        }

        private List<GelfPayload> Drain()
        {
            var payloads = new List<GelfPayload>();
            _queue.GetReportedGelfPayloads(payloads);
            return payloads;
        }

        [Fact]
        public void WhenLoggingNonStringStructuredValues_TheyAreIncludedAsAdditionalFields()
        {
            var logger = CreateLogger();

            logger.LogInformation("Order {orderId} placed by {customer} at {time}", 42, "Alice", new DateTime(2026, 12, 29, 10, 30, 0, DateTimeKind.Utc));

            var payload = Assert.Single(Drain());
            Assert.Equal("42", payload.AdditionalFields["_state_orderId"]);
            Assert.Equal("Alice", payload.AdditionalFields["_state_customer"]);
            // Invariant culture so the value does not depend on the host culture.
            Assert.Equal("12/29/2026 10:30:00", payload.AdditionalFields["_state_time"]);
        }

        [Fact]
        public void WhenLoggingScopeWithInvalidFieldCharacters_FieldNameIsSanitized()
        {
            var logger = CreateLogger();

            using var scope = logger.BeginScope(new Dictionary<string, object>
            {
                { "bad key!", "value" }
            });

            logger.LogInformation("hello");

            var payload = Assert.Single(Drain());
            Assert.True(payload.AdditionalFields.ContainsKey("_scope_bad_key_"),
                $"Expected sanitized field name, got: {string.Join(", ", payload.AdditionalFields.Keys)}");
        }

        [Theory]
        [InlineData(LogLevel.Trace, GelfLogLevel.Debug)]
        [InlineData(LogLevel.Debug, GelfLogLevel.Debug)]
        [InlineData(LogLevel.Information, GelfLogLevel.Information)]
        [InlineData(LogLevel.Warning, GelfLogLevel.Warning)]
        [InlineData(LogLevel.Error, GelfLogLevel.Error)]
        [InlineData(LogLevel.Critical, GelfLogLevel.Critical)]
        public void WhenLogging_TheSyslogLevelIsMappedCorrectly(LogLevel logLevel, GelfLogLevel expected)
        {
            var logger = CreateLogger();

            logger.Log(logLevel, "message");

            var payload = Assert.Single(Drain());
            Assert.Equal(expected, payload.Level);
        }

        [Fact]
        public void FactoryLevelFiltering_IsAppliedBeforeTheProviderSeesTheMessage()
        {
            // Documents that SetMinimumLevel/AddFilter filtering happens in the factory, not the provider.
            var logger = CreateLogger(minimumLevel: LogLevel.Warning);

            logger.LogInformation("filtered out");
            logger.LogWarning("gets through");

            var payload = Assert.Single(Drain());
            Assert.Equal("gets through", payload.ShortMessage);
        }

        [Fact]
        public void WhenLibrarySelfLogIsSuppressed_NothingIsEnqueued()
        {
            var logger = CreateLogger();

            using (GelfSelfLog.Suppress())
            {
                logger.LogError("library internal error");
            }

            Assert.Empty(Drain());

            // After suppression ends, normal logging works again.
            logger.LogInformation("normal");
            Assert.Single(Drain());
        }

        [Fact]
        public void WhenExceptionChainIsDeeperThanTheLimit_ItIsTruncated()
        {
            var logger = CreateLogger();

            Exception exception = new Exception("innermost");
            for (var i = 0; i < 40; i++)
            {
                exception = new Exception($"outer {i}", exception);
            }

            logger.LogError(exception, "failed");

            var payload = Assert.Single(Drain());

            var exceptionFieldCount = 0;
            foreach (var key in payload.AdditionalFields.Keys)
            {
                if (key.StartsWith("_Exception_Message_", StringComparison.Ordinal))
                {
                    exceptionFieldCount++;
                }
            }

            Assert.Equal(GelfLoggerMaxExceptionDepthForTest, exceptionFieldCount);
        }

        // Mirrors the private constant in GelfLogger so the test does not depend on internals layout beyond field names.
        private const int GelfLoggerMaxExceptionDepthForTest = 16;
    }
}