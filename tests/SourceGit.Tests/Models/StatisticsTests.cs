using Xunit;

using SourceGit.Models;

namespace SourceGit.Tests
{
    [TestCulture("en-US")]
    [Trait("Category", "Unit")]
    public class StatisticsTests
    {
        [Fact]
        public void StatisticsReport_WeeklyCommits_AggregatesAuthorsAndDailySamples()
        {
            var start = new DateTime(2024, 1, 1, 0, 0, 0, DateTimeKind.Local);
            var alice = new User("Alice±alice@example.org");
            var bob = new User("Bob±bob@example.org");
            var report = new StatisticsReport(StatisticsMode.ThisWeek, start);

            // Introduce the less frequent author first so Complete must reorder authors.
            report.AddCommit(start.AddHours(11), bob);
            report.AddCommit(start.AddHours(9), alice);
            report.AddCommit(start.AddHours(10), alice);
            report.AddCommit(start.AddDays(1).AddHours(9), alice);
            report.Complete();
            var samples = report.GetSamples(new StatisticsAuthor(alice, 3));
            var allAuthors = report.GetSamples(null!);

            Assert.Multiple(
                () => Assert.Equal(4, report.Total),
                () => Assert.Equal(new[] { (alice, 3), (bob, 1) }, report.Authors.Select(author => (author.User, author.Count))),
                () => Assert.Equal(7, samples.Count),
                () => Assert.Equal(start, samples.StartTime),
                () => Assert.Equal(start.AddDays(6), samples.EndTime),
                () => Assert.Equal(8, samples.MaxValue),
                () => Assert.Equal(("MON", 3, 2), samples.GetSample(start)),
                () => Assert.Equal(("TUE", 1, 1), samples.GetSample(start.AddDays(1))),
                () => Assert.Equal(("WED", 0, 0), samples.GetSample(start.AddDays(2))),
                () => Assert.Equal(("MON", 3, 0), allAuthors.GetSample(start)),
                () => Assert.True(samples.HasSpecialUser),
                () => Assert.False(allAuthors.HasSpecialUser));
        }

        [Fact]
        public void StatisticsReport_EmptyWeek_HasNoAuthorsOrDisplayedSamples()
        {
            var start = new DateTime(2024, 1, 1);
            var report = new StatisticsReport(StatisticsMode.ThisWeek, start);

            report.Complete();
            var samples = report.GetSamples(null!);

            Assert.Multiple(
                () => Assert.Equal(0, report.Total),
                () => Assert.Empty(report.Authors),
                () => Assert.Equal(0, samples.Count),
                () => Assert.Equal(8, samples.MaxValue),
                () => Assert.Equal(("MON", 0, 0), samples.GetSample(start)));
        }

        [Theory]
        [InlineData(0, 8, 0)]
        [InlineData(7, 8, 4)]
        [InlineData(8, 16, 4)]
        [InlineData(9, 16, 4)]
        [InlineData(15, 16, 4)]
        [InlineData(16, 24, 4)]
        [InlineData(17, 24, 4)]
        [InlineData(23, 24, 4)]
        [InlineData(24, 32, 4)]
        [InlineData(25, 32, 4)]
        [InlineData(29, 32, 4)]
        [InlineData(30, 40, 4)]
        public void StatisticsSamples_ScaleBoundaries_RoundsToDisplayBuckets(int maximum, int expectedScale, int expectedCount)
        {
            var start = new DateTime(2024, 11, 1);
            var end = new DateTime(2025, 2, 1);
            var samples = new StatisticsSamples(StatisticsMode.All, start, end, new Dictionary<DateTime, int> { [start] = maximum }, maximum);

            Assert.Multiple(
                () => Assert.Equal(expectedScale, samples.MaxValue),
                () => Assert.Equal(expectedCount, samples.Count),
                () => Assert.Equal(("2024/12", 0, 0), samples.GetSample(new DateTime(2024, 12, 1))));
        }

        [Theory]
        [InlineData(StatisticsMode.All, "2024/01")]
        [InlineData(StatisticsMode.ThisMonth, "01/01")]
        [InlineData(StatisticsMode.ThisWeek, "MON")]
        public void StatisticsSamples_SelectedUser_UsesModeLabelAndUserSubset(StatisticsMode mode, string expectedLabel)
        {
            var day = new DateTime(2024, 1, 1);
            var samples = new StatisticsSamples(mode, day, day, new Dictionary<DateTime, int> { [day] = 5 }, 5);

            Assert.Equal((expectedLabel, 5, 0), samples.GetSample(day));
            samples.WithUser(new Dictionary<DateTime, int> { [day] = 2 });

            Assert.Multiple(
                () => Assert.Equal((expectedLabel, 5, 2), samples.GetSample(day)),
                () => Assert.Equal(1, samples.Count));
        }

        [Fact]
        public void StatisticsSamples_NextTime_RollsAcrossYearAndDayBoundaries()
        {
            var january = new DateTime(2024, 1, 1);
            var monthly = new StatisticsSamples(StatisticsMode.All, january, january, [], 0);
            var daily = new StatisticsSamples(StatisticsMode.ThisWeek, january, january, [], 0);
            // Monthly buckets are stored as UTC month boundaries converted to local dates.
            var precedingDecember = new DateTimeOffset(2023, 12, 1, 0, 0, 0, TimeSpan.Zero).ToLocalTime().Date;
            var precedingFebruary = new DateTimeOffset(2024, 2, 1, 0, 0, 0, TimeSpan.Zero).ToLocalTime().Date;

            Assert.Multiple(
                () => Assert.Equal(precedingDecember, monthly.NextSampleTime(january)),
                () => Assert.Equal(precedingFebruary, monthly.NextSampleTime(new DateTime(2024, 3, 1))),
                () => Assert.Equal(new DateTime(2023, 12, 31), daily.NextSampleTime(january)),
                () => Assert.Equal(new DateTime(2024, 2, 29), daily.NextSampleTime(new DateTime(2024, 3, 1))));
        }
    }
}
