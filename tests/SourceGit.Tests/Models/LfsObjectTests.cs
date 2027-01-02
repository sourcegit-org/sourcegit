using Xunit;

using SourceGit.Models;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class LfsObjectTests
    {
        private const string Oid = "0123456789abcdef0123456789abcdef0123456789abcdef0123456789abcdef";

        [Theory]
        [MemberData(nameof(ValidPointers))]
        public void Parse_ValidPointer_ExtractsOidAndSize(string pointer, long expectedSize)
        {
            var result = LFSObject.Parse(pointer);

            Assert.NotNull(result);
            Assert.Multiple(
                () => Assert.Equal(Oid, result.Oid),
                () => Assert.Equal(expectedSize, result.Size));
        }

        [Theory]
        [MemberData(nameof(InvalidPointers))]
        public void Parse_MalformedPointer_ReturnsNull(string pointer)
        {
            Assert.Null(LFSObject.Parse(pointer));
        }

        [Fact]
        public void Parse_SizeBeyondInt64_ThrowsOverflowException()
        {
            var pointer = $"version https://git-lfs.github.com/spec/v1\noid sha256:{Oid}\nsize 9223372036854775808\n";

            Assert.Throws<OverflowException>(() => LFSObject.Parse(pointer));
        }

        public static IEnumerable<TheoryDataRow<string, long>> ValidPointers()
        {
            yield return new TheoryDataRow<string, long>($"version https://git-lfs.github.com/spec/v1\noid sha256:{Oid}\nsize 0", 0L)
            {
                TestDisplayName = "Parse_ValidPointer_ExtractsOidAndSize_EmptyFileWithoutFinalNewline",
                Label = "",
            };
            yield return new TheoryDataRow<string, long>($"version https://git-lfs.github.com/spec/v1\noid sha256:{Oid}\nsize 4294967296\n", 4294967296L)
            {
                TestDisplayName = "Parse_ValidPointer_ExtractsOidAndSize_LargeFileWithLf",
                Label = "",
            };
            yield return new TheoryDataRow<string, long>($"version https://git-lfs.github.com/spec/v1\r\noid sha256:{Oid}\r\nsize 42\r\n", 42L)
            {
                TestDisplayName = "Parse_ValidPointer_ExtractsOidAndSize_WindowsLineEndings",
                Label = "",
            };
        }

        public static IEnumerable<TheoryDataRow<string>> InvalidPointers()
        {
            (string Id, string Value)[] cases =
            [
                ("Empty", ""),
                ("WrongSpecification", $"version https://example.org/spec/v1\noid sha256:{Oid}\nsize 42\n"),
                ("MissingOid", "version https://git-lfs.github.com/spec/v1\nsize 42\n"),
                ("MissingSize", $"version https://git-lfs.github.com/spec/v1\noid sha256:{Oid}\n"),
                ("UppercaseOid", $"version https://git-lfs.github.com/spec/v1\noid sha256:{Oid.ToUpperInvariant()}\nsize 42\n"),
                ("NonHexOid", "version https://git-lfs.github.com/spec/v1\noid sha256:xyz\nsize 42\n"),
                ("NegativeSize", $"version https://git-lfs.github.com/spec/v1\noid sha256:{Oid}\nsize -1\n"),
                ("TrailingContent", $"version https://git-lfs.github.com/spec/v1\noid sha256:{Oid}\nsize 42\nextra"),
            ];

            foreach (var (id, value) in cases)
                yield return new TheoryDataRow<string>(value)
                {
                    TestDisplayName = $"Parse_MalformedPointer_ReturnsNull_{id}",
                    Label = "",
                };
        }
    }
}
