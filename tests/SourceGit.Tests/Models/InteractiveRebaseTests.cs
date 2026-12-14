using Xunit;
using SourceGit.Models;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class InteractiveRebaseTests
    {
        [Fact]
        public void WriteTodoList_PreservesJobOrderAndMapsEveryAction()
        {
            using var directory = new TestDirectory();
            var path = directory.WriteFile("todo", "stale todo");
            var jobs = new InteractiveRebaseJobCollection
            {
                Jobs =
                [
                    new() { SHA = "aaaa", Action = InteractiveRebaseAction.Reword, Message = "not part of todo" },
                    new() { SHA = "bbbb", Action = InteractiveRebaseAction.Pick },
                    new() { SHA = "cccc", Action = InteractiveRebaseAction.Edit },
                    new() { SHA = "dddd", Action = InteractiveRebaseAction.Squash },
                    new() { SHA = "eeee", Action = InteractiveRebaseAction.Fixup },
                    new() { SHA = "ffff", Action = InteractiveRebaseAction.Drop },
                ],
            };

            jobs.WriteTodoList(path);

            Assert.Equal(string.Join(Environment.NewLine,
                "r aaaa", "p bbbb", "e cccc", "s dddd", "f eeee", "d ffff", ""), File.ReadAllText(path));
        }

        [Fact]
        public void WriteTodoList_EmptyJobsTruncatesAnExistingTodo()
        {
            using var directory = new TestDirectory();
            var path = directory.WriteFile("todo", "pick old");

            new InteractiveRebaseJobCollection().WriteTodoList(path);

            Assert.Empty(File.ReadAllBytes(path));
        }

        [Theory]
        [InlineData(40, 4, TestDisplayName = "WriteCommitMessage_UsesLastCompletedAbbreviatedCommitAndPreservesMessage", Label = "")]
        [InlineData(64, 64, TestDisplayName = "WriteCommitMessage_AcceptsFullSha256AndPreservesMessage", Label = "")]
        public void WriteCommitMessage_UsesLastCompletedCommitAndPreservesMessage(int hashLength, int doneHashLength)
        {
            using var directory = new TestDirectory();
            var first = new string('a', hashLength);
            var current = "bcde" + new string('f', hashLength - 4);
            var done = directory.WriteFile("done", $"pick {first} earlier\r\nreword {current[..doneHashLength]} current subject\r\n\r\n");
            var message = directory.WriteFile("message", "old message");
            const string expected = "Fix na\u00efve parsing\n\nBody with spaces  \nCo-authored-by: Test <test@example.invalid>\n";
            var jobs = new InteractiveRebaseJobCollection
            {
                Jobs = [new() { SHA = first, Message = "first" }, new() { SHA = current, Message = expected }],
            };

            jobs.WriteCommitMessage(done, message);

            Assert.Equal(expected, File.ReadAllText(message));
        }

        [Theory]
        [InlineData("", TestDisplayName = "WriteCommitMessage_EmptyDonePreservesExistingMessage", Label = "")]
        [InlineData("\r\n \n", TestDisplayName = "WriteCommitMessage_WhitespaceDonePreservesExistingMessage", Label = "")]
        [InlineData("reword abc too short", TestDisplayName = "WriteCommitMessage_ShortHashPreservesExistingMessage", Label = "")]
        [InlineData("reword zzzz invalid hex", TestDisplayName = "WriteCommitMessage_InvalidHashPreservesExistingMessage", Label = "")]
        [InlineData("reword ffff unmatched", TestDisplayName = "WriteCommitMessage_UnknownCommitPreservesExistingMessage", Label = "")]
        [InlineData("# comment", TestDisplayName = "WriteCommitMessage_NonCommandPreservesExistingMessage", Label = "")]
        public void WriteCommitMessage_UnmatchedDonePreservesExistingMessage(string doneText)
        {
            using var directory = new TestDirectory();
            var done = directory.WriteFile("done", doneText);
            byte[] expected = [0xef, 0xbb, 0xbf, 0x61, 0x0d, 0x0a];
            var message = directory.WriteBytes("message", expected);
            var jobs = new InteractiveRebaseJobCollection { Jobs = [new() { SHA = new string('a', 40), Message = "replacement" }] };

            jobs.WriteCommitMessage(done, message);

            Assert.Equal(expected, File.ReadAllBytes(message));
        }
    }
}
