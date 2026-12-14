using Avalonia.Headless.XUnit;
using Xunit;
using SourceGit.Models;

namespace SourceGit.Tests
{
    [Trait("Category", "Headless")]
    public class CommitGraphTests
    {
        [AvaloniaFact]
        public void Generate_EmptyHistoryHasNoGeometry()
        {
            var graph = CommitGraph.Generate([], false, CommitGraphHighlighting.All, []);

            Assert.Multiple(
                () => Assert.Empty(graph.Paths),
                () => Assert.Empty(graph.Links),
                () => Assert.Empty(graph.Dots));
        }

        [AvaloniaFact]
        public void Generate_MergeAndHeadDotsFollowCommitOrderAndUseSeparateParentLanes()
        {
            var commits = MergeHistory();
            commits[1].Decorators.Add(new Decorator { Type = DecoratorType.CurrentBranchHead, Name = "main" });

            var graph = CommitGraph.Generate(commits, false, CommitGraphHighlighting.All, []);

            Assert.Multiple(
                () => Assert.Equal(new[]
                {
                    CommitGraph.DotType.Merge, CommitGraph.DotType.Head, CommitGraph.DotType.Default,
                    CommitGraph.DotType.Default, CommitGraph.DotType.Default,
                }, graph.Dots.Select(dot => dot.Type)),
                () => Assert.Equal(new[] { 0.5, 1.5, 2.5, 3.5, 4.5 }, graph.Dots.Select(dot => dot.Center.Y)),
                () => Assert.Equal(2, graph.Paths.Count),
                () => Assert.True(graph.Dots[1].Center.X < graph.Dots[2].Center.X),
                () => Assert.Equal(graph.Dots.Select(dot => dot.Color), commits.Select(commit => commit.Color)),
                () => Assert.All(commits.Select((commit, i) => commit.LeftMargin > graph.Dots[i].Center.X), item => Assert.True(item)));
        }

        [AvaloniaTheory]
        [MemberData(nameof(HighlightCases))]
        public void Generate_HighlightsOnlyTheRequestedBranchesAndAncestors(CommitGraphHighlighting mode, string selected, bool[] expected)
        {
            var commits = MergeHistory();
            commits[0].IsMerged = true;
            var selectedSet = string.IsNullOrEmpty(selected) ? new HashSet<string>() : [selected];

            var graph = CommitGraph.Generate(commits, false, mode, selectedSet);

            Assert.Multiple(
                () => Assert.Equal(expected, commits.Select(commit => commit.IsHighlightedInGraph)),
                () => Assert.Equal(expected, graph.Dots.Select(dot => dot.IsHighlighted)));
        }

        [AvaloniaFact]
        public void Generate_SelectedFirstParentKeepsTheSecondaryPathVisibleButUnhighlighted()
        {
            var allParents = CommitGraph.Generate(MergeHistory(), false, CommitGraphHighlighting.SelectedCommitsOnly, ["merge"]);
            var firstParent = CommitGraph.Generate(MergeHistory(), false, CommitGraphHighlighting.SelectedCommitsOnlyFirstParent, ["merge"]);

            Assert.Multiple(
                () => Assert.Equal(new[] { true, true }, allParents.Paths.Select(path => path.IsHighlighted)),
                () => Assert.Equal(new[] { true, false }, firstParent.Paths.Select(path => path.IsHighlighted)),
                () => Assert.Equal(allParents.Paths[1].Points, firstParent.Paths[1].Points));
        }

        [AvaloniaFact]
        public void Generate_FirstParentModeOmitsTheSecondaryParentPath()
        {
            List<Commit> CreateHistory() =>
            [
                new() { SHA = "merge", Parents = ["root", "outside-visible-history"] },
                new() { SHA = "root" },
            ];
            var allParents = CommitGraph.Generate(CreateHistory(), false, CommitGraphHighlighting.All, []);
            var firstParent = CommitGraph.Generate(CreateHistory(), true, CommitGraphHighlighting.All, []);

            Assert.Multiple(
                () => Assert.Equal(2, allParents.Paths.Count),
                () => Assert.Single(firstParent.Paths),
                () => Assert.Equal(allParents.Dots.Select(dot => dot.Center), firstParent.Dots.Select(dot => dot.Center)),
                () => Assert.Equal(firstParent.Dots[0].Center, firstParent.Paths[0].Points.First()),
                () => Assert.Equal(firstParent.Dots[1].Center, firstParent.Paths[0].Points.Last()));
        }

        [AvaloniaFact]
        public void Generate_SecondaryParentInExistingLane_EmitsConnectorUnlessFirstParentOnly()
        {
            List<Commit> CreateHistory() =>
            [
                new() { SHA = "top", Parents = ["merge", "side"] },
                new() { SHA = "merge", Parents = ["root", "side"] },
                new() { SHA = "side", Parents = ["root"] },
                new() { SHA = "root" },
            ];
            var allParents = CommitGraph.Generate(CreateHistory(), false, CommitGraphHighlighting.All, []);
            var firstParent = CommitGraph.Generate(CreateHistory(), true, CommitGraphHighlighting.All, []);

            var link = Assert.Single(allParents.Links);
            Assert.Multiple(
                () => Assert.Equal(new Avalonia.Point(10, 1.5), link.Start),
                () => Assert.Equal(new Avalonia.Point(22, 1.5), link.Control),
                () => Assert.Equal(new Avalonia.Point(22, 2), link.End),
                () => Assert.Equal(allParents.Dots[2].Color, link.Color),
                () => Assert.True(link.IsHighlighted),
                () => Assert.Empty(firstParent.Links));
        }

        private static List<Commit> MergeHistory() =>
        [
            new() { SHA = "merge", Parents = ["left", "right"] },
            new() { SHA = "left", Parents = ["root"] },
            new() { SHA = "right", Parents = ["root"] },
            new() { SHA = "root" },
            new() { SHA = "unrelated" },
        ];

        public static IEnumerable<TheoryDataRow<CommitGraphHighlighting, string, bool[]>> HighlightCases()
        {
            yield return new TheoryDataRow<CommitGraphHighlighting, string, bool[]>(CommitGraphHighlighting.All, "", new[] { true, true, true, true, true })
            {
                TestDisplayName = "Generate_HighlightAllIncludesEveryCommit",
                Label = "",
            };
            yield return new TheoryDataRow<CommitGraphHighlighting, string, bool[]>(CommitGraphHighlighting.CurrentBranchOnly, "", new[] { true, true, true, true, false })
            {
                TestDisplayName = "Generate_CurrentBranchExcludesUnrelatedHistory",
                Label = "",
            };
            yield return new TheoryDataRow<CommitGraphHighlighting, string, bool[]>(CommitGraphHighlighting.SelectedCommitsOnly, "left", new[] { false, true, false, true, false })
            {
                TestDisplayName = "Generate_SelectedBranchHighlightsItsAncestors",
                Label = "",
            };
            yield return new TheoryDataRow<CommitGraphHighlighting, string, bool[]>(CommitGraphHighlighting.SelectedCommitsOnly, "merge", new[] { true, true, true, true, false })
            {
                TestDisplayName = "Generate_SelectedMergeHighlightsBothParents",
                Label = "",
            };
            yield return new TheoryDataRow<CommitGraphHighlighting, string, bool[]>(CommitGraphHighlighting.SelectedCommitsOnlyFirstParent, "merge", new[] { true, true, false, true, false })
            {
                TestDisplayName = "Generate_SelectedFirstParentExcludesTheMergedBranch",
                Label = "",
            };
            yield return new TheoryDataRow<CommitGraphHighlighting, string, bool[]>(CommitGraphHighlighting.CurrentBranchAndSelectedCommits, "unrelated", new[] { true, true, true, true, true })
            {
                TestDisplayName = "Generate_CurrentAndSelectedCombinesBothSets",
                Label = "",
            };
            yield return new TheoryDataRow<CommitGraphHighlighting, string, bool[]>(CommitGraphHighlighting.SelectedCommitsOnly, "", new[] { false, false, false, false, false })
            {
                TestDisplayName = "Generate_EmptySelectionHighlightsNothing",
                Label = "",
            };
        }
    }
}
