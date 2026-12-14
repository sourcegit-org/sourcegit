using System.Text.Json;
using Xunit;
using OpenAI.Chat;
using SourceGit.AI;

namespace SourceGit.Tests
{
    public class ChatToolsTests
    {
        [Fact]
        [Trait("Category", "Unit")]
        public async Task ProcessAsync_RejectsMalformedJsonBeforeStartingGit()
        {
            var messages = new List<string>();
            var call = CreateCall("{");

            await Assert.ThrowsAnyAsync<JsonException>(() => ChatTools.ProcessAsync(call, "unused", "", messages.Add));
            Assert.Empty(messages);
        }

        [Fact]
        [Trait("Category", "Unit")]
        public async Task ProcessAsync_RejectsUnknownToolsBeforeStartingGit()
        {
            var messages = new List<string>();
            var call = ChatToolCall.CreateFunctionToolCall("fixture-call", "UnknownTool", BinaryData.FromString("{}"));

            var exception = await Assert.ThrowsAsync<NotSupportedException>(() => ChatTools.ProcessAsync(call, "unused", "", messages.Add));
            Assert.Multiple(
                () => Assert.Contains("UnknownTool", exception.Message),
                () => Assert.Empty(messages));
        }

        [Fact]
        [Trait("Category", "Unit")]
        public async Task ProcessAsync_RequiresAFileArgument()
        {
            var messages = new List<string>();

            await Assert.ThrowsAsync<ArgumentException>(() => ChatTools.ProcessAsync(CreateCall("{}"), "unused", "", messages.Add));
            Assert.Empty(messages);
        }

        [Theory]
        [InlineData("[]", TestDisplayName = "ProcessAsync_RejectsNonObjectArguments", Label = "")]
        [InlineData("{\"file\":123}", TestDisplayName = "ProcessAsync_RejectsNonStringFile", Label = "")]
        [Trait("Category", "Unit")]
        public async Task ProcessAsync_RejectsWrongArgumentTypesBeforeStartingGit(string arguments)
        {
            var messages = new List<string>();

            await Assert.ThrowsAsync<InvalidOperationException>(() => ChatTools.ProcessAsync(CreateCall(arguments), "unused", "", messages.Add));
            Assert.Empty(messages);
        }

        [Fact]
        [Trait("Category", "Integration")]
        public async Task ProcessAsync_ReturnsOnlyTheSelectedStagedDiffAndPreservesCallId()
        {
            using var repository = new GitRepository();
            repository.WriteFile("selected file.txt", "base\n");
            repository.WriteFile("other.txt", "other base\n");
            await repository.CommitAsync("initial");
            repository.WriteFile("selected file.txt", "staged change\n");
            repository.WriteFile("other.txt", "other staged\n");
            await repository.GitAsync("add", "--all");
            repository.WriteFile("selected file.txt", "unstaged change\n");
            var messages = new List<string>();
            var expected = await repository.GitAsync("diff", "--no-color", "--no-ext-diff", "--diff-algorithm=minimal", "--cached", "--", "selected file.txt");

            var result = await ChatTools.ProcessAsync(CreateCall("{\"file\":\"selected file.txt\"}"), repository.Path, "", messages.Add);
            var text = string.Concat(result.Content.Select(part => part.Text));

            Assert.Multiple(
                () => Assert.Equal("fixture-call", result.ToolCallId),
                () => Assert.Equal(new[] { "Read changes in file: selected file.txt" }, messages),
                () => Assert.Equal(expected, text),
                () => Assert.Contains("-base\n", text),
                () => Assert.Contains("+staged change\n", text),
                () => Assert.DoesNotContain("unstaged change", text),
                () => Assert.DoesNotContain("other.txt", text));
        }

        [Fact]
        [Trait("Category", "Integration")]
        public async Task ProcessAsync_FailedGitReadReturnsAnEmptyToolMessage()
        {
            using var directory = new TestDirectory();
            var messages = new List<string>();

            var result = await ChatTools.ProcessAsync(CreateCall("{\"file\":\"file.txt\"}"), directory.Path, "", messages.Add);

            Assert.Multiple(
                () => Assert.Equal("fixture-call", result.ToolCallId),
                () => Assert.Empty(string.Concat(result.Content.Select(part => part.Text))),
                () => Assert.Equal(new[] { "Read changes in file: file.txt" }, messages));
        }

        [Fact]
        [Trait("Category", "Integration")]
        public async Task ProcessAsync_RenamedFileIncludesTheOriginalPath()
        {
            using var repository = new GitRepository();
            repository.WriteFile("before.txt", "unchanged content\n");
            await repository.CommitAsync("initial");
            await repository.GitAsync("mv", "before.txt", "after.txt");

            var result = await ChatTools.ProcessAsync(CreateCall("{\"file\":\"after.txt\",\"originalFile\":\"before.txt\"}"), repository.Path, "", _ => { });
            var text = string.Concat(result.Content.Select(part => part.Text));

            Assert.Multiple(
                () => Assert.Equal("fixture-call", result.ToolCallId),
                () => Assert.Equal("diff --git a/before.txt b/after.txt\nsimilarity index 100%\nrename from before.txt\nrename to after.txt\n", text));
        }

        private static ChatToolCall CreateCall(string arguments) => ChatToolCall.CreateFunctionToolCall(
            "fixture-call", ChatTools.GetDetailChangesInFile.FunctionName, BinaryData.FromString(arguments));
    }
}
