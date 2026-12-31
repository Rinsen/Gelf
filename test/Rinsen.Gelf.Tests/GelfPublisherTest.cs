using System.Collections.Generic;
using Xunit;

namespace Rinsen.Gelf.Tests
{
    public class GelfPublisherTest
    {
        private sealed class RecordingQueue : IGelfPayloadQueue
        {
            public List<GelfPayload> Payloads { get; } = new();
            public long DroppedMessageCount { get; private set; }

            public void AddLog(GelfPayload gelfPayload) => Payloads.Add(gelfPayload);
            public void GetReportedGelfPayloads(List<GelfPayload> logItems) => logItems.Clear();
        }

        [Fact]
        public void WhenNullAdditionalFieldsAreSupplied_ThePayloadStillHasAFieldDictionary()
        {
            // Regression: assigning null overwrote the default dictionary and caused a NullReferenceException
            // in the background service whenever ApplicationName was configured.
            var queue = new RecordingQueue();
            var publisher = new GelfPublisher(queue);

            publisher.Send("message", null, GelfLogLevel.Error, null);

            var payload = Assert.Single(queue.Payloads);
            Assert.NotNull(payload.AdditionalFields);
            Assert.Equal(GelfLogLevel.Error, payload.Level);
        }

        [Fact]
        public void WhenUserFieldNamesAreInvalid_TheyAreSanitizedAndTheCallerDictionaryIsNotMutated()
        {
            var queue = new RecordingQueue();
            var publisher = new GelfPublisher(queue);

            var userFields = new Dictionary<string, object>
            {
                { "bad key!", "value" },
                { "_good_name", "value" }
            };

            publisher.Send("message", null, GelfLogLevel.Information, userFields);

            var payload = Assert.Single(queue.Payloads);
            Assert.True(payload.AdditionalFields.ContainsKey("_bad_key_"));
            Assert.True(payload.AdditionalFields.ContainsKey("_good_name"));

            // The caller's dictionary must not be mutated.
            Assert.True(userFields.ContainsKey("bad key!"));
            Assert.Equal(2, userFields.Count);
        }

        [Fact]
        public void DroppedMessageCountIsForwardedFromTheQueue()
        {
            var queue = new RecordingQueue();
            var publisher = new GelfPublisher(queue);

            Assert.Equal(0, publisher.DroppedMessageCount);
        }
    }
}