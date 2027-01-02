using Xunit;

using SourceGit.Models;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class SafeDirectoriesTests
    {
        [Theory]
        [InlineData("fatal: detected dubious ownership in repository at '/repo'", true)]
        [InlineData("fatal: UNSAFE REPOSITORY found", true)]
        [InlineData("fatal: not a git repository", false)]
        [InlineData(" ", false)]
        [InlineData(null, false)]
        public void IsUntrustedRepository_KnownDiagnostics_DistinguishesOwnershipErrors(string? output, bool expected)
        {
            Assert.Equal(expected, SafeDirectories.IsUntrustedRepository(output!));
        }

        [Theory]
        [MemberData(nameof(GitHints))]
        public void TryGetSafeDirectoryValue_GitHint_PrefersAndDequotesSuggestedPath(string hint, string expected)
        {
            var result = SafeDirectories.TryGetSafeDirectoryValue("/fallback", hint, out var value);

            Assert.Multiple(
                () => Assert.True(result),
                () => Assert.Equal(expected, value));
        }

        [Theory]
        [InlineData("")]
        [InlineData("git config --global --add safe.directory '/unterminated")]
        [InlineData("git config --global --add safe.directory '/bad'quote'")]
        public void TryGetSafeDirectoryValue_MissingOrMalformedHint_NormalizesFallback(string hint)
        {
            var result = SafeDirectories.TryGetSafeDirectoryValue("C:\\work\\repo\\", hint, out var value);

            Assert.Multiple(
                () => Assert.True(result),
                () => Assert.Equal("C:/work/repo", value));
        }

        [Fact]
        public void TryGetSafeDirectoryValue_UncFallback_UsesPlatformSpecificGitPrefix()
        {
            var result = SafeDirectories.TryGetSafeDirectoryValue("\\\\server\\share\\repo\\", "", out var value);

            Assert.Multiple(
                () => Assert.True(result),
                () => Assert.Equal(OperatingSystem.IsWindows() ? "%(prefix)///server/share/repo" : "//server/share/repo", value));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        public void TryGetSafeDirectoryValue_NoPathOrHint_ReturnsFalse(string? path)
        {
            var result = SafeDirectories.TryGetSafeDirectoryValue(path!, "", out var value);

            Assert.Multiple(
                () => Assert.False(result),
                () => Assert.Empty(value));
        }

        public static IEnumerable<TheoryDataRow<string, string>> GitHints()
        {
            yield return new TheoryDataRow<string, string>("git config --global --add safe.directory /suggested/repo", "/suggested/repo")
            {
                TestDisplayName = "TryGetSafeDirectoryValue_GitHint_PrefersAndDequotesSuggestedPath_Unquoted",
                Label = "",
            };
            yield return new TheoryDataRow<string, string>("git config --global --add safe.directory \"C:/team repo\"", "C:/team repo")
            {
                TestDisplayName = "TryGetSafeDirectoryValue_GitHint_PrefersAndDequotesSuggestedPath_DoubleQuoted",
                Label = "",
            };
            yield return new TheoryDataRow<string, string>("fatal: ownership\r\n\tgit config --global --add safe.directory '/team'\\''s'\\!'repo'\r\n", "/team's!repo")
            {
                TestDisplayName = "TryGetSafeDirectoryValue_GitHint_PrefersAndDequotesSuggestedPath_GitEscapesAndCrLf",
                Label = "",
            };
        }
    }
}
