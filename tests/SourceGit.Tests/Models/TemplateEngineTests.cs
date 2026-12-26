using Xunit;

using SourceGit.Models;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class TemplateEngineTests
    {
        [Fact]
        public void Eval_KnownVariablesAndUnknownVariable_ExpandsContextInOrder()
        {
            var engine = new TemplateEngine();

            var result = engine.Eval("${branch_name}|${files_num}|${files}|${pure_files}|${unknown}", Branch(), Changes());

            Assert.Equal("feature/ticket-42|3|src/a.cs, docs/b.md, README|a.cs, b.md, README|", result);
        }

        [Theory]
        [InlineData("${files:0}", " and 3 other files")]
        [InlineData("${files:1}", "src/a.cs and 2 other files")]
        [InlineData("${files:3}", "src/a.cs, docs/b.md, README")]
        [InlineData("${files:4}", "src/a.cs, docs/b.md, README")]
        [InlineData("${pure_files:0}", " and 3 other files")]
        [InlineData("${pure_files:1}", "a.cs and 2 other files")]
        [InlineData("${pure_files:3}", "a.cs, b.md, README")]
        [InlineData("${pure_files:4}", "a.cs, b.md, README")]
        [InlineData("${branch_name:1}", "")]
        public void Eval_FileSlices_HandlesZeroInteriorExactAndOversizedLimits(string template, string expected)
        {
            Assert.Equal(expected, new TemplateEngine().Eval(template, Branch(), Changes()));
        }

        [Fact]
        public void Eval_EmptyChanges_ProducesZeroCountAndEmptyLists()
        {
            var result = new TemplateEngine().Eval("${files_num}|${files}|${pure_files}|${files:2}|${pure_files:0}", Branch(), []);

            Assert.Equal("0||||", result);
        }

        [Fact]
        public void Eval_EscapedDollarBackslashAndOrdinaryBackslash_PreservesLiteralText()
        {
            var result = new TemplateEngine().Eval("\\${branch_name}|\\\\|\\path", Branch(), Changes());

            Assert.Equal("${branch_name}|\\|\\path", result);
        }

        [Theory]
        [InlineData("${branch_name/[a-z]+/X}", "X/X-42")]
        [InlineData("${branch_name/TICKET/issue}", "feature/issue-42")]
        [InlineData("${branch_name/^feature\\//}", "ticket-42")]
        [InlineData("${branch_name/ticket/issue\\}}", "feature/issue}-42")]
        [InlineData("${branch_name/(ticket)-(\\d+)/$2:$1}", "feature/42:ticket")]
        [InlineData("${branch_name/^feature\\/(ticket)-(\\d+)/issue\\}-$2}", "issue}-42")]
        [InlineData("${unknown/.+/replacement}", "")]
        public void Eval_RegexVariables_HandlesCaseCapturesAndEscapedDelimiters(string template, string expected)
        {
            Assert.Equal(expected, new TemplateEngine().Eval(template, Branch(), Changes()));
        }

        [Theory]
        [InlineData("${}")]
        [InlineData("${files:x}")]
        [InlineData("${files:-1}")]
        [InlineData("${branch_name")]
        [InlineData("${branch_name/[/replacement}")]
        [InlineData("$bare")]
        public void Eval_MalformedTokens_PreservesInput(string template)
        {
            Assert.Equal(template, new TemplateEngine().Eval(template, Branch(), Changes()));
        }

        [Fact]
        public void Eval_RegexPatternOrReplacementWithNewline_PreservesMalformedToken()
        {
            var engine = new TemplateEngine();

            Assert.Multiple(
                () => Assert.Equal("${branch_name/ticket\n/replacement}", engine.Eval("${branch_name/ticket\n/replacement}", Branch(), Changes())),
                () => Assert.Equal("${branch_name/ticket/replacement\n}", engine.Eval("${branch_name/ticket/replacement\n}", Branch(), Changes())));
        }

        [Fact]
        public void Eval_ReusedEngine_ResetsPriorTokens()
        {
            var engine = new TemplateEngine();

            Assert.Equal("feature/ticket-42: src/a.cs and 2 other files", engine.Eval("${branch_name}: ${files:1}", Branch(), Changes()));
            Assert.Equal("second", engine.Eval("second", Branch(), []));
        }

        private static Branch Branch() => new() { Name = "feature/ticket-42" };

        private static List<Change> Changes() =>
        [
            new() { Path = "src/a.cs" },
            new() { Path = "docs/b.md" },
            new() { Path = "README" },
        ];
    }
}
