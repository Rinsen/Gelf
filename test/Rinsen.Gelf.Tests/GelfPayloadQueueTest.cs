using System;
using System.Collections.Generic;
using Xunit;

namespace Rinsen.Gelf.Tests
{
    public class GelfPayloadQueueTest
    {
        [Fact]
        public void WhenQueueIsFull_MessagesAreDroppedAndCounted()
        {
            var options = new GelfOptions { MaxQueueSize = 10, ProcessingBatchSize = 100 };
            var queue = new GelfPayloadQueue(options);

            for (var i = 0; i < 25; i++)
            {
                queue.AddLog(Payload($"message {i}"));
            }

            Assert.Equal(15, queue.DroppedMessageCount);

            var drained = new List<GelfPayload>();
            queue.GetReportedGelfPayloads(drained);
            Assert.Equal(10, drained.Count);
        }

        [Fact]
        public void GetReportedGelfPayloads_RespectsProcessingBatchSize()
        {
            var options = new GelfOptions { MaxQueueSize = 100, ProcessingBatchSize = 3 };
            var queue = new GelfPayloadQueue(options);

            for (var i = 0; i < 10; i++)
            {
                queue.AddLog(Payload($"message {i}"));
            }

            var drained = new List<GelfPayload>();
            queue.GetReportedGelfPayloads(drained);

            Assert.Equal(3, drained.Count);
        }

        [Fact]
        public void WhenSensitiveDataFilterIsConfigured_StringValuesAreRedacted()
        {
            var options = new GelfOptions
            {
                MaxQueueSize = 100,
                ProcessingBatchSize = 100,
                SensitiveDataFilter = value => value.Replace("hunter2", "***")
            };
            var queue = new GelfPayloadQueue(options);

            queue.AddLog(new GelfPayload
            {
                ShortMessage = "password is hunter2",
                AdditionalFields = new Dictionary<string, object>
                {
                    { "_secret", "hunter2" },
                    { "_number", 42 }
                }
            });

            var drained = new List<GelfPayload>();
            queue.GetReportedGelfPayloads(drained);

            var payload = Assert.Single(drained);
            Assert.Equal("password is ***", payload.ShortMessage);
            Assert.Equal("***", payload.AdditionalFields["_secret"]);
            // Non-string values are untouched by the filter.
            Assert.Equal(42, payload.AdditionalFields["_number"]);
        }

        [Fact]
        public void WhenSensitiveDataFilterThrows_MessageIsDroppedNotSentUnredacted()
        {
            var options = new GelfOptions
            {
                MaxQueueSize = 100,
                ProcessingBatchSize = 100,
                SensitiveDataFilter = _ => throw new InvalidOperationException("filter bug")
            };
            var queue = new GelfPayloadQueue(options);

            queue.AddLog(Payload("message"));

            Assert.Equal(1, queue.DroppedMessageCount);

            var drained = new List<GelfPayload>();
            queue.GetReportedGelfPayloads(drained);
            Assert.Empty(drained);
        }

        private static GelfPayload Payload(string shortMessage)
        {
            return new GelfPayload { ShortMessage = shortMessage };
        }
    }
}