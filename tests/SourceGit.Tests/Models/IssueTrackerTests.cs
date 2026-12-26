using Xunit;

using SourceGit.Models;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class IssueTrackerTests
    {
        [Fact]
        public void Matches_CaptureGroupsAndMultipleOccurrences_ProducesExactLinksAndOffsets()
        {
            var tracker = new IssueTracker { RegexString = @"([A-Z]+)-(\d+)", URLTemplate = "https://issues.example/$1/$2" };
            var collector = new InlineElementCollector();

            tracker.Matches(collector, "Fix APP-12 and LIB-34");

            Assert.Equal(new[]
            {
                (InlineElementType.Link, 4, 6, "https://issues.example/APP/12"),
                (InlineElementType.Link, 15, 6, "https://issues.example/LIB/34"),
            }, Elements(collector));
        }

        [Fact]
        public void Matches_ExistingInlineOverlap_SkipsOnlyIntersectingRanges()
        {
            var tracker = new IssueTracker { RegexString = @"#(\d+)", URLTemplate = "https://issues.example/$1" };
            var collector = new InlineElementCollector();
            collector.Add(new InlineElement(InlineElementType.Code, 4, 3, ""));
            collector.Add(new InlineElement(InlineElementType.Keyword, 15, 1, ""));

            tracker.Matches(collector, "Fix #12 and #34!");
            collector.Sort();

            Assert.Equal(new[]
            {
                (InlineElementType.Code, 4, 3, ""),
                (InlineElementType.Link, 12, 3, "https://issues.example/34"),
                (InlineElementType.Keyword, 15, 1, ""),
            }, Elements(collector));

            collector.Clear();
            Assert.Multiple(
                () => Assert.Equal(0, collector.Count),
                () => Assert.Null(collector.Intersect(4, 3)));
        }

        [Theory]
        [InlineData(2, 3, false)]
        [InlineData(2, 4, true)]
        [InlineData(5, 1, true)]
        [InlineData(7, 2, true)]
        [InlineData(8, 1, false)]
        public void IsIntersecting_RangeBoundaries_UsesExclusiveEnd(int start, int length, bool expected)
        {
            var element = new InlineElement(InlineElementType.Link, 5, 3, "https://example.org");

            Assert.Equal(expected, element.IsIntersecting(start, length));
        }

        [Fact]
        public void Matches_InvalidRegexThenRecovery_StopsAndRestoresLinkMatching()
        {
            var tracker = new IssueTracker { RegexString = @"#(\d+)", URLTemplate = "https://issues.example/$1" };
            var collector = new InlineElementCollector();

            tracker.Matches(collector, "#12");
            Assert.Equal(new[] { (InlineElementType.Link, 0, 3, "https://issues.example/12") }, Elements(collector));

            tracker.RegexString = "[";
            collector.Clear();
            tracker.Matches(collector, "#34");
            Assert.Multiple(
                () => Assert.False(tracker.IsRegexValid),
                () => Assert.Equal(0, collector.Count));

            tracker.RegexString = @"#(\d+)";
            tracker.Matches(collector, "#34");
            Assert.Multiple(
                () => Assert.True(tracker.IsRegexValid),
                () => Assert.Equal(new[] { (InlineElementType.Link, 0, 3, "https://issues.example/34") }, Elements(collector)));
        }

        [Fact]
        public void Matches_AbsentUrlAndUnmatchedOptionalGroup_UsesOnlyConfiguredCaptures()
        {
            var tracker = new IssueTracker { RegexString = @"#(\d+)(?:-([A-Z]+))?", URLTemplate = "" };
            var collector = new InlineElementCollector();

            tracker.Matches(collector, "#12");
            Assert.Equal(0, collector.Count);

            tracker.URLTemplate = "https://issues.example/$1/$2";
            tracker.Matches(collector, "#12");
            Assert.Equal(new[] { (InlineElementType.Link, 0, 3, "https://issues.example/12/$2") }, Elements(collector));
        }

        private static (InlineElementType, int, int, string)[] Elements(InlineElementCollector collector) =>
            Enumerable.Range(0, collector.Count)
                .Select(index => (collector[index].Type, collector[index].Start, collector[index].Length, collector[index].Link))
                .ToArray();
    }
}
