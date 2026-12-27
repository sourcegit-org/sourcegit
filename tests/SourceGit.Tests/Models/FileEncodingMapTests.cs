using System;
using System.IO;
using System.Text;
using System.Threading.Tasks;

using SourceGit.Models;

using Xunit;

namespace SourceGit.Tests
{
    public class FileEncodingMapTests
    {
        [Fact]
        public void UsesUtf8WhenNoRuleMatches()
        {
            var map = FileEncodingMap.Parse(string.Empty);

            Assert.Equal("utf-8", map.Resolve("src/Program.cs").Name);
            Assert.Equal("utf-8", FileEncodingMap.Empty.Resolve("README.md").Name);
        }

        [Fact]
        public void ParsesPathSections()
        {
            var map = FileEncodingMap.Parse("""
                [path:/]
                encoding = utf-8

                [path:src/legacy]
                encoding = gb18030

                [path:src/new]
                encoding = utf-8
                """);

            Assert.Equal("utf-8", map.Resolve("README.md").Name);
            Assert.Equal("gb18030", map.Resolve("src/legacy").Name);
            Assert.Equal("gb18030", map.Resolve("src/legacy/a.c").Name);
            Assert.Equal("gb18030", map.Resolve("src/legacy/deep/a.c").Name);
            Assert.Equal("utf-8", map.Resolve("src/new/a.c").Name);
        }

        [Fact]
        public void DirectoryRuleDoesNotMatchSiblingWithSamePrefix()
        {
            var map = FileEncodingMap.Parse("""
                [path:src/legacy]
                encoding = gb18030
                """);

            Assert.Equal("utf-8", map.Resolve("src/legacy2/a.c").Name);
            Assert.Equal("utf-8", map.Resolve("src/legacy-old/a.c").Name);
        }

        [Fact]
        public void ExactFileRuleWinsOverDirectoryRule()
        {
            var map = FileEncodingMap.Parse("""
                [path:src/legacy]
                encoding = gb18030

                [path:src/legacy/utf8.txt]
                encoding = utf-8
                """);

            Assert.Equal("utf-8", map.Resolve("src/legacy/utf8.txt").Name);
            Assert.Equal("gb18030", map.Resolve("src/legacy/gbk.txt").Name);
        }

        [Fact]
        public void LongestPathWins()
        {
            var map = FileEncodingMap.Parse("""
                [path:src]
                encoding = gb18030

                [path:src/legacy]
                encoding = utf-8
                """);

            Assert.Equal("gb18030", map.Resolve("src/a.c").Name);
            Assert.Equal("utf-8", map.Resolve("src/legacy/a.c").Name);
        }

        [Fact]
        public void RootRuleHasLowestPriority()
        {
            var map = FileEncodingMap.Parse("""
                [path:/]
                encoding = gb18030

                [path:src]
                encoding = utf-8
                """);

            Assert.Equal("gb18030", map.Resolve("README.md").Name);
            Assert.Equal("utf-8", map.Resolve("src/a.c").Name);
        }

        [Fact]
        public void GlobsAndExtensionsAreNotSupported()
        {
            var map = FileEncodingMap.Parse("""
                [path:*.txt]
                encoding = gb18030

                [path:docs]
                encoding = gb18030

                [path:docs/*.txt]
                encoding = utf-8
                """);

            Assert.Equal("utf-8", map.Resolve("a.txt").Name);
            Assert.Equal("gb18030", map.Resolve("docs/a.txt").Name);
        }

        [Fact]
        public void NormalizesRulePaths()
        {
            var map = FileEncodingMap.Parse("""
                [path:/src\legacy/]
                encoding = gb18030
                """);

            Assert.Equal("gb18030", map.Resolve("src/legacy/a.c").Name);
            Assert.Equal("utf-8", map.Resolve("src/legacy2/a.c").Name);
        }

        [Fact]
        public void IgnoresInvalidEncodingNames()
        {
            var map = FileEncodingMap.Parse("""
                [path:src/legacy]
                encoding = not-an-encoding
                """);

            Assert.Equal("utf-8", map.Resolve("src/legacy/a.c").Name);
        }

        [Fact]
        public void IgnoresUnknownKeysAndKeysWithoutSection()
        {
            var map = FileEncodingMap.Parse("""
                encoding = gb18030

                [path:src/legacy]
                fallback = gb18030

                [.gitattributes]
                encoding = gb18030
                """);

            Assert.Equal("utf-8", map.Resolve("src/legacy/a.c").Name);
        }

        [Fact]
        public void SupportsCommentsSpacesAndCrLf()
        {
            var map = FileEncodingMap.Parse("# comment\r\n\r\n  [path:src/legacy]  \r\n  encoding = gb18030  \r\n; another comment\r\n");

            Assert.Equal("gb18030", map.Resolve("src/legacy/a.c").Name);
        }

        [Fact]
        public void LastDefinitionOfSamePathWins()
        {
            var map = FileEncodingMap.Parse("""
                [path:src/legacy]
                encoding = gb18030

                [path:src/legacy]
                encoding = utf-8
                """);

            Assert.Equal("utf-8", map.Resolve("src/legacy/a.c").Name);
        }

        [Fact]
        public void PathsAreCaseSensitive()
        {
            var map = FileEncodingMap.Parse("""
                [path:Src/Legacy]
                encoding = gb18030
                """);

            Assert.Equal("gb18030", map.Resolve("Src/Legacy/a.c").Name);
            Assert.Equal("utf-8", map.Resolve("src/legacy/a.c").Name);
        }

        [Fact]
        public void LoadsConfigFileFromRepositoryRoot()
        {
            var repo = Path.Combine(Path.GetTempPath(), $"sourcegit-tests-{Guid.NewGuid():N}");
            Directory.CreateDirectory(repo);

            try
            {
                File.WriteAllText(Path.Combine(repo, FileEncodingMap.FILE_NAME), "[path:legacy]\nencoding = gb18030\n");

                var map = FileEncodingMap.Get(repo);
                Assert.Equal("gb18030", map.Resolve("legacy/a.c").Name);
                Assert.Equal("utf-8", map.Resolve("src/a.c").Name);

                File.Delete(Path.Combine(repo, FileEncodingMap.FILE_NAME));
                Assert.Equal("utf-8", FileEncodingMap.Get(repo).Resolve("legacy/a.c").Name);
            }
            finally
            {
                Directory.Delete(repo, true);
            }
        }
    }

    public class FileEncodingDecoderTests
    {
        [Fact]
        public void DecodesGb18030Content()
        {
            var rule = FileEncodingMap.Parse("[path:legacy]\nencoding = gb18030\n").Resolve("legacy/a.c");
            var bytes = Encoding.GetEncoding("gb18030").GetBytes("中文内容");

            var text = FileEncodingDecoder.Decode(bytes, 0, bytes.Length, rule, out var failed);

            Assert.False(failed);
            Assert.Equal("中文内容", text);
        }

        [Fact]
        public void ReportsFailedBytesWithoutTryingOtherEncodings()
        {
            var rule = FileEncodingMap.Parse("[path:legacy]\nencoding = utf-8\n").Resolve("legacy/a.c");
            var bytes = new byte[] { 0x41, 0xFF, 0x42 };

            var text = FileEncodingDecoder.Decode(bytes, 0, bytes.Length, rule, out var failed);

            Assert.True(failed);
            Assert.Equal("A\uFFFDB", text);
        }

        [Fact]
        public void ReportsFailedBytesOfConfiguredEncoding()
        {
            var rule = FileEncodingMap.Parse("[path:legacy]\nencoding = gb18030\n").Resolve("legacy/a.c");
            var bytes = new byte[] { 0x81, 0x20 };

            FileEncodingDecoder.Decode(bytes, 0, bytes.Length, rule, out var failed);

            Assert.True(failed);
        }

        [Fact]
        public void StripsUtf8Bom()
        {
            var rule = FileEncodingMap.Parse(string.Empty).Resolve("src/a.c");
            var bytes = new byte[] { 0xEF, 0xBB, 0xBF, 0x41, 0x42 };

            var (text, failed) = FileEncodingDecoder.DecodeAll(bytes, rule);

            Assert.False(failed);
            Assert.Equal("AB", text);
        }

        [Fact]
        public async Task ReadsTextFromStream()
        {
            var rule = FileEncodingMap.Parse(string.Empty).Resolve("src/a.c");
            using var stream = new MemoryStream(Encoding.UTF8.GetBytes("line1\nline2\n"));

            var (text, failed) = await FileEncodingDecoder.ReadAllTextAsync(stream, rule);

            Assert.False(failed);
            Assert.Equal("line1\nline2\n", text);
        }
    }
}
