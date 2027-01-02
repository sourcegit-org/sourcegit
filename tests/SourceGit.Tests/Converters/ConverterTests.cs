using System.Globalization;
using System.Text;
using System.Text.Json;

using Avalonia.Data.Converters;
using Avalonia.Styling;

using Xunit;

using SourceGit.Converters;

using StringConverters = SourceGit.Converters.StringConverters;

namespace SourceGit.Tests
{
    [TestCulture("en-US")]
    [Trait("Category", "Unit")]
    public class ConverterTests
    {
        [Fact]
        public void DateTimeConverter_RoundTrip_UsesFixedUtcWireFormat()
        {
            var options = new JsonSerializerOptions();
            options.Converters.Add(new DateTimeConverter());
            var instant = new DateTime(2024, 2, 29, 12, 34, 56, DateTimeKind.Utc);

            var json = JsonSerializer.Serialize(instant, options);
            var loaded = JsonSerializer.Deserialize<DateTime>(json, options);

            Assert.Multiple(
                () => Assert.Equal("\"2024-02-29T12:34:56Z\"", json),
                () => Assert.Equal(DateTimeKind.Local, loaded.Kind),
                () => Assert.Equal(instant, loaded.ToUniversalTime()));
        }

        [Fact]
        public void DateTimeConverter_AlternateWireFormat_RejectsInput()
        {
            Assert.Throws<FormatException>(() => ReadDateTime("\"2024-02-29T12:34:56+00:00\""));
        }

        [Theory]
        [InlineData(0L, "0 B")]
        [InlineData(1023L, "1,023 B")]
        [InlineData(1024L, "1 KB (1,024)")]
        [InlineData(1025L, "1 KB (1,025)")]
        [InlineData(1536L, "1.5 KB (1,536)")]
        [InlineData(1048575L, "1.02E+03 KB (1,048,575)")]
        [InlineData(1048576L, "1 MB (1,048,576)")]
        [InlineData(1048577L, "1 MB (1,048,577)")]
        [InlineData(1073741823L, "1.02E+03 MB (1,073,741,823)")]
        [InlineData(1073741824L, "1 GB (1,073,741,824)")]
        [InlineData(1073741825L, "1 GB (1,073,741,825)")]
        public void ToFileSize_UnitBoundaries_FormatsBytesAndScaledSize(long value, string expected)
        {
            Assert.Equal(expected, Convert(LongConverters.ToFileSize, value));
        }

        [Theory]
        [InlineData(null, "")]
        [InlineData("", "")]
        [InlineData("123456789", "123456789")]
        [InlineData("1234567890", "1234567890")]
        [InlineData("12345678901", "1234567890")]
        public void ToShortSha_LengthBoundaries_TruncatesOnlyLongHashes(string? value, string expected)
        {
            Assert.Equal(expected, Convert(StringConverters.ToShortSHA, value));
        }

        [Theory]
        [InlineData(null, "")]
        [InlineData("refs/heads/main", "main")]
        [InlineData("refs/remotes/origin/main", "origin/main")]
        [InlineData("refs/tags/v1", "refs/tags/v1")]
        [InlineData("prefix/refs/heads/main", "prefix/refs/heads/main")]
        public void TrimRefsPrefix_KnownAndUnknownReferences_RemovesOnlySupportedLeadingPrefixes(string? value, string expected)
        {
            Assert.Equal(expected, Convert(StringConverters.TrimRefsPrefix, value));
        }

        [Fact]
        public void ToWindowTitle_MissingValues_UsesApplicationFallbacks()
        {
            Assert.Multiple(
                () => Assert.Equal("SourceGit", StringConverters.ToWindowTitle.Convert([], typeof(string), null!, CultureInfo.InvariantCulture)),
                () => Assert.Equal("SourceGit", StringConverters.ToWindowTitle.Convert(["only"], typeof(string), null!, CultureInfo.InvariantCulture)),
                () => Assert.Equal("Repositories - Unnamed", StringConverters.ToWindowTitle.Convert([null!, ""], typeof(string), null!, CultureInfo.InvariantCulture)),
                () => Assert.Equal("Work - Team", StringConverters.ToWindowTitle.Convert(["Work", "Team"], typeof(string), null!, CultureInfo.InvariantCulture)),
                () => Assert.Equal("Work - Unnamed", StringConverters.ToWindowTitle.Convert(["Work", null!], typeof(string), null!, CultureInfo.InvariantCulture)));
        }

        [Fact]
        public void ToTheme_KnownNamesAndFallbacks_ConvertsBothDirections()
        {
            Assert.Multiple(
                () => Assert.Same(ThemeVariant.Light, Convert(StringConverters.ToTheme, "lIgHt")),
                () => Assert.Same(ThemeVariant.Dark, Convert(StringConverters.ToTheme, "DARK")),
                () => Assert.Same(ThemeVariant.Default, Convert(StringConverters.ToTheme, null)),
                () => Assert.Same(ThemeVariant.Default, Convert(StringConverters.ToTheme, "unknown")),
                () => Assert.Equal("Light", StringConverters.ToTheme.ConvertBack(ThemeVariant.Light, typeof(string), null!, CultureInfo.InvariantCulture)),
                () => Assert.Null(StringConverters.ToTheme.ConvertBack(new object(), typeof(string), null!, CultureInfo.InvariantCulture)));
        }

        [Theory]
        [InlineData(998, "998")]
        [InlineData(999, "999")]
        [InlineData(1000, "999+")]
        public void ToBadgeWithLimit_AtAndBeyondCapacity_Uses999Plus(int value, string expected)
        {
            Assert.Equal(expected, Convert(IntConverters.ToBadgeWithLimit, value));
        }

        [Fact]
        public void StringExtensions_QuotedArguments_EscapesQuotesWithoutChangingBackslashes()
        {
            const string input = "path\\with \"quotes\"";

            Assert.Multiple(
                () => Assert.Equal("path\\with \\\"quotes\\\"", input.Escaped()),
                () => Assert.Equal("\"path\\with \\\"quotes\\\"\"", input.Quoted()),
                () => Assert.Equal("\"\"", "".Quoted()));
        }

        [Fact]
        public void StringExtensions_BreMetacharacters_EscapesOnlyBasicRegexOperators()
        {
            Assert.Multiple(
                () => Assert.Equal(@"\\\.\[\*\^\$\{+?()}", @"\.[*^${+?()}".EscapeForBRE()),
                () => Assert.Empty("".EscapeForBRE()));
        }

        private static object? Convert(IValueConverter converter, object? value) =>
            converter.Convert(value!, typeof(string), null!, CultureInfo.InvariantCulture);

        private static DateTime ReadDateTime(string json)
        {
            var reader = new Utf8JsonReader(Encoding.UTF8.GetBytes(json));
            reader.Read();
            return new DateTimeConverter().Read(ref reader, typeof(DateTime), new JsonSerializerOptions());
        }
    }
}
