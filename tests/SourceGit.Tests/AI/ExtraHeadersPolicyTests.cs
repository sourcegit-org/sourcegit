using System.ClientModel.Primitives;
using Xunit;
using SourceGit.AI;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class ExtraHeadersPolicyTests
    {
        [Theory]
        [InlineData(false, TestDisplayName = "ExtraHeaders_SynchronousPipelineTrimsParsesAndContinuesOnce", Label = "")]
        [InlineData(true, TestDisplayName = "ExtraHeaders_AsynchronousPipelineTrimsParsesAndContinuesOnce", Label = "")]
        public async Task ExtraHeaders_ParsesHeaderLinesAndPassesTheSameMessage(bool asynchronous)
        {
            // Only create an SDK request. The terminal policy never sends it.
            var client = ClientPipeline.Create(new ClientPipelineOptions());
            using var message = client.CreateMessage();
            message.Request.Headers.Add("X-Existing", "preserved");
            var policy = new ExtraHeadersPolicy("  X-First : value  \r\nX-Url: https://example.invalid:8443/path\ninvalid\r: missing-key\nX-Empty:   \n\r\n");
            var terminal = new RecordingPolicy();
            PipelinePolicy[] pipeline = [policy, terminal];

            if (asynchronous)
                await policy.ProcessAsync(message, pipeline, 0);
            else
                policy.Process(message, pipeline, 0);

            Assert.Multiple(
                () => Assert.Same(message, terminal.SeenMessage),
                () => Assert.Equal(asynchronous ? 0 : 1, terminal.SyncCalls),
                () => Assert.Equal(asynchronous ? 1 : 0, terminal.AsyncCalls),
                () => Assert.Equal(new[]
                {
                    "X-Existing=preserved", "X-First=value", "X-Url=https://example.invalid:8443/path",
                }.Order(StringComparer.Ordinal), terminal.Headers.Order(StringComparer.Ordinal)));
        }

        private sealed class RecordingPolicy : PipelinePolicy
        {
            public PipelineMessage? SeenMessage { get; private set; }
            public string[] Headers { get; private set; } = [];
            public int SyncCalls { get; private set; }
            public int AsyncCalls { get; private set; }

            public override void Process(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
            {
                SyncCalls++;
                Record(message);
            }

            public override ValueTask ProcessAsync(PipelineMessage message, IReadOnlyList<PipelinePolicy> pipeline, int currentIndex)
            {
                AsyncCalls++;
                Record(message);
                return ValueTask.CompletedTask;
            }

            private void Record(PipelineMessage message)
            {
                SeenMessage = message;
                Headers = message.Request.Headers.Select(pair => $"{pair.Key}={pair.Value}").ToArray();
            }
        }
    }
}
