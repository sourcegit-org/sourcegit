using System.Collections;

using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class TreeStateTests
    {
        [Fact]
        public void ChangeTree_BuildSortsFoldersBeforeFilesNumericallyAndAssignsDepths()
        {
            var changes = Changes("file10.txt", "src/file10.cs", "folder2/nested/a.txt", "file2.txt", "src/file2.cs", "folder10/a.txt");

            var tree = ViewModels.ChangeTreeNode.Build(changes, [], false);

            Assert.Equal(new[] { "folder2", "folder10", "src", "file2.txt", "file10.txt" }, tree.Select(x => x.FullPath));
            Assert.Equal(new[]
            {
                ("folder2", 0), ("folder2/nested", 1), ("folder2/nested/a.txt", 2),
                ("folder10", 0), ("folder10/a.txt", 1),
                ("src", 0), ("src/file2.cs", 1), ("src/file10.cs", 1), ("file2.txt", 0), ("file10.txt", 0),
            }, FlattenChanges(tree).Select(x => (x.FullPath, x.Depth)));
            Assert.Equal(changes.OrderBy(change => change!.Path, StringComparer.Ordinal), FlattenChanges(tree).Where(x => !x.IsFolder).Select(x => x.Change).OrderBy(change => change!.Path, StringComparer.Ordinal));
            Assert.Empty(ViewModels.ChangeTreeNode.Build([], [], false));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void ChangeTree_CompactsOnlySingleFolderChainsAndPreservesFoldState(bool compact)
        {
            var changes = Changes("src/features/a.cs", "other/child/a.txt", "other/root.txt");

            var tree = ViewModels.ChangeTreeNode.Build(changes, ["src/features"], compact);
            var src = tree.Single(x => x.FullPath.StartsWith("src", StringComparison.Ordinal));
            var other = tree.Single(x => x.FullPath == "other");

            Assert.Equal(compact ? "src/features" : "src", src.FullPath);
            Assert.Equal(compact ? "src / features" : "src", src.DisplayName);
            Assert.Equal(!compact, src.IsExpanded);
            Assert.Equal(compact ? "src/features/a.cs" : "src/features", src.Children[0].FullPath);
            Assert.Equal(1, src.Children[0].Depth);
            if (!compact)
                Assert.False(src.Children[0].IsExpanded);
            Assert.Equal(new[] { "other/child", "other/root.txt" }, other.Children.Select(x => x.FullPath));
        }

        [Fact]
        public void ChangeSelection_OverlappingFolderAndLeafNodesAreUniqueAndRetainFolderIntent()
        {
            var changes = Changes("src/a.cs", "src/nested/b.cs", "readme.md");
            var folder = ViewModels.ChangeTreeNode.Build(changes, [], false)[0];
            var leaf = FlattenChanges([folder]).Single(x => x.FullPath == "src/a.cs");

            var selection = new ViewModels.ChangeSelection(new ArrayList { folder, leaf });
            var onlyFolder = new ViewModels.ChangeSelection(new ArrayList { folder });

            Assert.Equal(changes.Take(2).OrderBy(change => change!.Path, StringComparer.Ordinal), selection.Changes.OrderBy(change => change!.Path, StringComparer.Ordinal));
            Assert.Equal(2, selection.Count);
            Assert.True(selection.HasFolder);
            Assert.False(selection.IsSingleFolder);
            Assert.True(onlyFolder.IsSingleFolder);
            Assert.Equal("src", onlyFolder.SingleFolderPath);
            Assert.Equal(changes.Take(2).OrderBy(change => change!.Path, StringComparer.Ordinal), onlyFolder.Changes.OrderBy(change => change!.Path, StringComparer.Ordinal));
            Assert.Empty(new ViewModels.ChangeSelection(null).Changes);
        }

        [Fact]
        public void ChangeSelection_ReorderedFilesAreUnchangedButFolderIntentDiffers()
        {
            var changes = Changes("src/a.cs", "src/b.cs");
            var selected = new ViewModels.ChangeSelection(changes);
            var reverse = new ViewModels.ChangeSelection(changes.AsEnumerable().Reverse().ToArray());
            var folder = ViewModels.ChangeTreeNode.Build(changes, [], false)[0];

            Assert.False(selected.IsChanged(reverse));
            Assert.True(selected.IsChanged(new ViewModels.ChangeSelection(new ArrayList { folder })));
            Assert.True(selected.IsChanged(new ViewModels.ChangeSelection(Changes("src/a.cs", "src/b.cs"))));
            Assert.True(selected.IsChanged(null));
        }

        [Fact]
        public void BranchTree_BuildPreservesExpandedFoldersAndRevealsCurrentBranch()
        {
            var builder = new ViewModels.BranchTreeNode.Builder(Models.BranchSortMode.Name, Models.BranchSortMode.Name);
            builder.SetExpandedNodes(["refs/heads/saved", "refs/heads/removed"]);
            var current = Branch("feature/nested/current", 4);
            current.IsCurrent = true;

            builder.Run([Branch("saved/one", 1), Branch("feature/other", 2), current, Branch("closed/one", 3)], [], false);

            var nodes = FlattenBranches(builder.Locals).ToDictionary(x => x.Path);
            Assert.True(nodes["refs/heads/saved"].IsExpanded);
            Assert.True(nodes["refs/heads/feature"].IsExpanded);
            Assert.True(nodes["refs/heads/feature/nested"].IsExpanded);
            Assert.False(nodes["refs/heads/closed"].IsExpanded);
            Assert.Equal(2, nodes["refs/heads/feature"].Counter);
            Assert.Equal("(2)", nodes["refs/heads/feature"].BranchesCount);
            Assert.Same(current, nodes["refs/heads/feature/nested/current"].Backend);
            Assert.True(nodes["refs/heads/feature/nested/current"].IsCurrent);
            Assert.Equal(new[] { "refs/heads/removed" }, builder.InvalidExpandedNodes);
        }

        [Theory]
        [InlineData(Models.BranchSortMode.Name)]
        [InlineData(Models.BranchSortMode.CommitterDate)]
        public void BranchTree_BuildSortsGroupsAndLeavesByConfiguredMode(Models.BranchSortMode mode)
        {
            var builder = new ViewModels.BranchTreeNode.Builder(mode, mode);
            builder.Run([Branch("release10", 3), Branch("release2", 2), Branch("feature/z", 4), Branch("feature/a", 1), Branch("fix/b", 6)],
                [new Models.Remote { Name = "zeta" }, new Models.Remote { Name = "alpha" }], false);

            Assert.Equal(mode == Models.BranchSortMode.Name
                ? new[] { "feature", "fix", "release2", "release10" }
                : new[] { "fix", "feature", "release10", "release2" }, builder.Locals.Select(x => x.Name));
            Assert.Equal(mode == Models.BranchSortMode.Name
                ? new[] { "a", "z" }
                : new[] { "z", "a" }, builder.Locals.Single(x => x.Name == "feature").Children.Select(x => x.Name));
            Assert.Equal(mode == Models.BranchSortMode.Name
                ? new[] { "alpha", "zeta" }
                : new[] { "zeta", "alpha" }, builder.Remotes.Select(x => x.Name));

            var tie = new ViewModels.BranchTreeNode.Builder(mode, mode);
            tie.Run([Branch("topic10", 8), Branch("topic2", 8)], [], true);
            Assert.Equal(new[] { "topic2", "topic10" }, tie.Locals.Select(x => x.Name));
        }

        [Theory]
        [InlineData(Models.BranchSortMode.Name, Models.BranchSortMode.CommitterDate,
            new[] { "release2", "release10" }, new[] { "z", "a" },
            TestDisplayName = "BranchTree_BuildSortsLocalAndRemoteBranchesIndependently_LocalNameRemoteDate", Label = "")]
        [InlineData(Models.BranchSortMode.CommitterDate, Models.BranchSortMode.Name,
            new[] { "release10", "release2" }, new[] { "a", "z" },
            TestDisplayName = "BranchTree_BuildSortsLocalAndRemoteBranchesIndependently_LocalDateRemoteName", Label = "")]
        public void BranchTree_BuildSortsLocalAndRemoteBranchesIndependently(Models.BranchSortMode localMode, Models.BranchSortMode remoteMode, string[] expectedLocals, string[] expectedRemotes)
        {
            var builder = new ViewModels.BranchTreeNode.Builder(localMode, remoteMode);

            builder.Run([Branch("release10", 2), Branch("release2", 1), Branch("a", 1, "origin"), Branch("z", 2, "origin")],
                [new Models.Remote { Name = "origin" }], false);

            var remote = Assert.Single(builder.Remotes);
            Assert.Multiple(
                () => Assert.Equal(expectedLocals, builder.Locals.Select(x => x.Name)),
                () => Assert.Equal(expectedRemotes, remote.Children.Select(x => x.Name)));
        }

        [Fact]
        public void BranchTree_BuildAttachesOnlyConfiguredRemoteBranches()
        {
            var known = Branch("feature/work", 5, "origin");
            var builder = new ViewModels.BranchTreeNode.Builder(Models.BranchSortMode.Name, Models.BranchSortMode.Name);

            builder.Run([Branch("main", 1), known, Branch("main", 2, "missing")], [new Models.Remote { Name = "origin" }], true);

            Assert.Equal(new[] { "refs/heads/main" }, builder.Locals.Select(x => x.Path));
            var remote = builder.Remotes.Single();
            Assert.Equal("refs/remotes/origin", remote.Path);
            Assert.True(remote.IsExpanded);
            Assert.Equal(1, remote.Counter);
            Assert.True(remote.Children.Single().IsExpanded);
            Assert.Equal(new[] { "refs/remotes/origin/feature", "refs/remotes/origin/feature/work" }, FlattenBranches(remote.Children).Select(x => x.Path));
            Assert.Same(known, remote.Children.Single().Children.Single().Backend);
        }

        [Fact]
        public void TagTree_ExpandCollapseAndRebuildPreserveVisibleExpansion()
        {
            var tags = Tags("loose", "releases/v1/tag1", "releases/v1/tag2", "releases/v2", "z-last");
            var tree = ViewModels.TagCollectionAsTree.Build(tags, null);
            Assert.Equal(new[] { "releases", "loose", "z-last" }, tree.Rows.Select(x => x.FullPath));
            var root = tree.Tree[0];
            tree.ToggleExpand(root);
            var nested = root.Children.Single(x => x.FullPath == "releases/v1");
            tree.ToggleExpand(nested);
            Assert.Equal(new[]
            {
                ("releases", 0), ("releases/v1", 1), ("releases/v1/tag1", 2), ("releases/v1/tag2", 2), ("releases/v2", 1), ("loose", 0), ("z-last", 0),
            }, tree.Rows.Select(x => (x.FullPath, x.Depth)));

            tree.ToggleExpand(root);
            Assert.Equal(new[] { "releases", "loose", "z-last" }, tree.Rows.Select(x => x.FullPath));
            tree.ToggleExpand(root);
            Assert.Equal(7, tree.Rows.Count);
            tags.Add(new Models.Tag { Name = "releases/v1/tag3" });
            var rebuilt = ViewModels.TagCollectionAsTree.Build(tags, tree);

            Assert.Equal(new[] { "releases", "releases/v1", "releases/v1/tag1", "releases/v1/tag2", "releases/v1/tag3", "releases/v2", "loose", "z-last" }, rebuilt.Rows.Select(x => x.FullPath));
            Assert.Equal(4, rebuilt.Tree[0].Counter);
            Assert.Equal(3, rebuilt.Tree[0].Children[0].Counter);
            Assert.Empty(ViewModels.TagCollectionAsTree.Build([], null).Rows);
        }

        [Fact]
        public void TagTree_ClearSelectionResetsHiddenDescendantsAndFiltersOnlyLeaves()
        {
            var tree = ViewModels.TagCollectionAsTree.Build(Tags("releases/one", "releases/two"), null);
            var root = tree.Tree[0];
            tree.ToggleExpand(root);
            var selected = root.Children[0];
            tree.UpdateSelection(new ArrayList { selected });
            Assert.True(selected.IsSelected);
            tree.ToggleExpand(root);
            tree.ClearSelection();
            Assert.False(selected.IsSelected);

            root.FilterMode = Models.FilterMode.Excluded;
            root.Children[1].FilterMode = Models.FilterMode.Excluded;
            root.UpdateFilterMode(new Dictionary<string, Models.FilterMode> { ["releases/one"] = Models.FilterMode.Included });
            Assert.Equal(Models.FilterMode.Excluded, root.FilterMode);
            Assert.Equal(new[] { Models.FilterMode.Included, Models.FilterMode.None }, root.Children.Select(x => x.FilterMode));
        }

        [Fact]
        public void TagList_SelectionUpdatesAndClearsContiguousGroups()
        {
            var list = new ViewModels.TagCollectionAsList(Tags("one", "two", "three", "four"));
            list.UpdateSelection(new ArrayList { list.TagItems[0], list.TagItems[1], list.TagItems[3] });

            Assert.Equal(new[] { true, true, false, true }, list.TagItems.Select(x => x.IsSelected));
            Assert.Equal(new[] { (4.0, 0.0), (0.0, 4.0), (4.0, 4.0), (4.0, 4.0) }, list.TagItems.Select(x => (x.CornerRadius.TopLeft, x.CornerRadius.BottomLeft)));
            list.ClearSelection();
            Assert.All(list.TagItems.Select(x => x.IsSelected), item => Assert.False(item));
            Assert.All(list.TagItems.Select(x => x.CornerRadius), item => Assert.Equal(new Avalonia.CornerRadius(4), item));
        }

        [Fact]
        public void SubmoduleTree_ExpandCollapseAndRebuildPreserveRowsAndDirtyLeaves()
        {
            var modules = new List<Models.Submodule>
            {
                new() { Path = "loose" },
                new() { Path = "vendor/tools/a", Status = Models.SubmoduleStatus.Modified },
                new() { Path = "vendor/tools/b", Status = Models.SubmoduleStatus.NotInited },
                new() { Path = "vendor/c" },
            };
            var tree = ViewModels.SubmoduleCollectionAsTree.Build(modules, null);
            var root = tree.Tree[0];
            tree.ToggleExpand(root);
            tree.ToggleExpand(root.Children[0]);
            Assert.Equal(new[]
            {
                ("vendor", 0), ("vendor/tools", 1), ("vendor/tools/a", 2), ("vendor/tools/b", 2), ("vendor/c", 1), ("loose", 0),
            }, tree.Rows.Select(x => (x.FullPath, x.Depth)));
            Assert.Equal(new[] { true, false, false, false }, tree.Rows.Where(x => !x.IsFolder).Select(x => x.IsDirty));

            tree.ToggleExpand(root);
            Assert.Equal(new[] { "vendor", "loose" }, tree.Rows.Select(x => x.FullPath));
            tree.ToggleExpand(root);
            modules.Add(new Models.Submodule { Path = "vendor/tools/d" });
            var rebuilt = ViewModels.SubmoduleCollectionAsTree.Build(modules, tree);
            Assert.Equal(new[] { "vendor", "vendor/tools", "vendor/tools/a", "vendor/tools/b", "vendor/tools/d", "vendor/c", "loose" }, rebuilt.Rows.Select(x => x.FullPath));
            Assert.Equal(4, rebuilt.Tree[0].Counter);
            Assert.Equal(3, rebuilt.Tree[0].Children[0].Counter);
            Assert.Same(modules[1], rebuilt.Rows.Single(x => x.FullPath == "vendor/tools/a").Module);
            Assert.Empty(ViewModels.SubmoduleCollectionAsTree.Build([], null).Rows);
        }

        private static List<Models.Change> Changes(params string[] paths) => paths.Select(path => new Models.Change { Path = path }).ToList();
        private static List<Models.Tag> Tags(params string[] names) => names.Select(name => new Models.Tag { Name = name }).ToList();

        private static Models.Branch Branch(string name, ulong date, string? remote = null) => new()
        {
            Name = name,
            FullName = remote == null ? $"refs/heads/{name}" : $"refs/remotes/{remote}/{name}",
            IsLocal = remote == null,
            Remote = remote ?? string.Empty,
            CommitterDate = date,
            Head = new string('1', 40),
        };

        private static IEnumerable<ViewModels.ChangeTreeNode> FlattenChanges(IEnumerable<ViewModels.ChangeTreeNode> nodes)
        {
            foreach (var node in nodes)
            {
                yield return node;
                foreach (var child in FlattenChanges(node.Children))
                    yield return child;
            }
        }

        private static IEnumerable<ViewModels.BranchTreeNode> FlattenBranches(IEnumerable<ViewModels.BranchTreeNode> nodes)
        {
            foreach (var node in nodes)
            {
                yield return node;
                foreach (var child in FlattenBranches(node.Children))
                    yield return child;
            }
        }
    }
}
