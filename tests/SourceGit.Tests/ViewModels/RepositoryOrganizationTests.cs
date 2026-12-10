using Avalonia.Collections;
using Avalonia.Headless.XUnit;

using Xunit;

namespace SourceGit.Tests
{
    public class RepositoryOrganizationTests
    {
        [Fact]
        [Trait("Category", "Unit")]
        public void Preferences_FindOrAddRepositoryNormalizesReusesAndMovesOnlyWhenRequested()
        {
            var preferences = new ViewModels.Preferences();
            var first = preferences.FindOrCreateGroupRecursive("Work/First");
            var second = preferences.FindOrCreateGroupRecursive("Work/Second");
            var node = preferences.FindOrAddNodeByRepositoryPath("C:\\code\\repo\\", first, false, false);
            node.Name = "Friendly repository";
            node.Bookmark = 3;

            var reused = preferences.FindOrAddNodeByRepositoryPath("C:/code/repo/", second, false, false);

            Assert.Same(node, reused);
            Assert.Equal("C:/code/repo", node.Id);
            Assert.True(node.IsRepository);
            Assert.Equal("Friendly repository", node.Name);
            Assert.Equal(3, node.Bookmark);
            Assert.Equal(new[] { node }, first.SubNodes);
            Assert.Empty(second.SubNodes);

            Assert.Same(node, preferences.FindOrAddNodeByRepositoryPath("C:/code/repo", second, true, false));
            Assert.Empty(first.SubNodes);
            Assert.Equal(new[] { node }, second.SubNodes);

            preferences.MoveNode(node, second, false);
            Assert.Empty(first.SubNodes);
            Assert.Equal(new[] { node }, second.SubNodes);
            Assert.Same(node, preferences.FindNode("C:/code/repo"));
        }

        [Fact]
        [Trait("Category", "Unit")]
        public void Preferences_GroupMoveAndRemoveKeepNestedCollectionsSorted()
        {
            var preferences = new ViewModels.Preferences();
            var group10 = preferences.FindOrCreateGroupRecursive("Group10/Child");
            var group2 = preferences.FindOrCreateGroupRecursive("Group2");
            Assert.True(group2.IsExpanded);
            Assert.False(group2.IsRepository);
            Assert.Same(group10, preferences.FindOrCreateGroupRecursive("Group10/Child"));
            var repo10 = preferences.FindOrAddNodeByRepositoryPath("/repos/repo10", null, false, false);
            var repo2 = preferences.FindOrAddNodeByRepositoryPath("/repos/repo2", null, false, false);
            Assert.Equal(new[] { "Group2", "Group10", "repo2", "repo10" }, preferences.RepositoryNodes.Select(x => x.Name));

            preferences.MoveNode(repo10, group10, false);
            preferences.MoveNode(repo2, group10, false);
            Assert.Equal(new[] { repo2, repo10 }, group10.SubNodes);
            Assert.Equal(new[] { "Group2", "Group10" }, preferences.RepositoryNodes.Select(x => x.Name));
            preferences.RemoveNode(repo2, false);
            Assert.Equal(new[] { repo10 }, group10.SubNodes);
            Assert.Null(preferences.FindNode(repo2.Id));
            Assert.Same(group2, preferences.FindNode(group2.Id));
            preferences.MoveNode(repo10, null, false);
            Assert.Empty(group10.SubNodes);
            Assert.Equal(new[] { "Group2", "Group10", "repo10" }, preferences.RepositoryNodes.Select(x => x.Name));
        }

        [Fact]
        [Trait("Category", "Unit")]
        public void Preferences_ActiveWorkspaceUsesMarkedWorkspaceOrActivatesFirst()
        {
            var first = new ViewModels.Workspace { Name = "first" };
            var second = new ViewModels.Workspace { Name = "second", IsActive = true };
            var preferences = new ViewModels.Preferences { Workspaces = [first, second] };

            Assert.Same(second, preferences.GetActiveWorkspace());
            Assert.False(first.IsActive);
            second.IsActive = false;
            Assert.Same(first, preferences.GetActiveWorkspace());
            Assert.True(first.IsActive);
            Assert.False(second.IsActive);
        }

        [AvaloniaFact]
        [Trait("Category", "Headless")]
        public void Welcome_FilterMatchesNamesPathsAndGroupsThenClearingRestoresVisibility()
        {
            using var state = new TestPreferencesScope();
            var alpha = Repo("Alpha", "/repos/ui");
            var beta = Repo("Beta", "/repos/special/backend");
            var tools = Group("Tools", alpha, beta);
            var other = Repo("Other", "/repos/other");
            state.Preferences.RepositoryNodes = [tools, other];
            var welcome = ViewModels.Welcome.Instance;
            welcome.Refresh();

            welcome.SearchFilter = "ALPHA";
            Assert.Equal(new[] { tools, alpha }, welcome.Rows);
            Assert.False(beta.IsVisible);
            welcome.SearchFilter = "SPECIAL";
            Assert.Equal(new[] { tools, beta }, welcome.Rows);
            welcome.SearchFilter = "tools";
            Assert.Equal(new[] { tools, alpha, beta }, welcome.Rows);
            Assert.True(alpha.IsVisible && beta.IsVisible);
            tools.IsExpanded = false;
            welcome.Refresh();
            Assert.Equal(new[] { tools }, welcome.Rows);
            Assert.False(tools.IsExpanded);
            welcome.SearchFilter = "absent";
            Assert.Empty(welcome.Rows);
            welcome.SearchFilter = "  ";
            Assert.Equal(new[] { tools, other }, welcome.Rows);
            Assert.All(new[] { tools, alpha, beta, other }.Select(x => x.IsVisible), item => Assert.True(item));
            tools.IsExpanded = true;
            welcome.ClearSearchFilter();
            Assert.Equal(new[] { tools, alpha, beta, other }, welcome.Rows);
        }

        [AvaloniaFact]
        [Trait("Category", "Headless")]
        public void Welcome_CollapseRemovesOnlyDescendantsAndReopensNestedExpansion()
        {
            using var state = new TestPreferencesScope();
            var repository = Repo("Repository", "/repos/work");
            var nested = Group("Nested", repository);
            var root = Group("Root", nested);
            var last = Repo("Last", "/repos/last");
            state.Preferences.RepositoryNodes = [root, last];
            var welcome = ViewModels.Welcome.Instance;
            welcome.Refresh();
            Assert.Equal(new[] { ("Root", 0), ("Nested", 1), ("Repository", 2), ("Last", 0) }, welcome.Rows.Select(x => (x.Name, x.Depth)));

            welcome.ToggleNodeIsExpanded(root);
            Assert.Equal(new[] { root, last }, welcome.Rows);
            Assert.True(nested.IsExpanded);
            welcome.ToggleNodeIsExpanded(root);
            Assert.Equal(new[] { root, nested, repository, last }, welcome.Rows);
            Assert.Same(repository, welcome.FindNodeById(repository.Id));
            Assert.Same(nested, welcome.FindParentGroup(repository));
            Assert.Null(welcome.FindParentGroup(root));
            Assert.Null(welcome.FindNodeById("missing"));
        }

        [AvaloniaFact]
        [Trait("Category", "Headless")]
        public void ConfigureWorkspace_ReorderKeepsBothCollectionsInSyncAndProtectsActiveWorkspace()
        {
            using var state = new TestPreferencesScope();
            var first = new ViewModels.Workspace { Name = "first", IsActive = true };
            var second = new ViewModels.Workspace { Name = "second" };
            var third = new ViewModels.Workspace { Name = "third" };
            state.Preferences.Workspaces = [first, second, third];
            var configure = new ViewModels.ConfigureWorkspace { Selected = second };

            configure.MoveSelectedUp();
            AssertWorkspaceOrder(configure, state.Preferences, second, first, third);
            configure.MoveSelectedUp();
            AssertWorkspaceOrder(configure, state.Preferences, second, first, third);
            configure.MoveSelectedDown();
            configure.MoveSelectedDown();
            configure.MoveSelectedDown();
            AssertWorkspaceOrder(configure, state.Preferences, first, third, second);

            configure.Selected = first;
            Assert.False(configure.CanDeleteSelected);
            configure.Delete();
            AssertWorkspaceOrder(configure, state.Preferences, first, third, second);
            configure.Selected = third;
            Assert.True(configure.CanDeleteSelected);
            configure.Delete();
            AssertWorkspaceOrder(configure, state.Preferences, first, second);

            configure.Add();
            var added = configure.Selected;
            Assert.NotSame(first, added);
            Assert.NotSame(second, added);
            Assert.False(added.IsActive);
            Assert.True(configure.CanDeleteSelected);
            AssertWorkspaceOrder(configure, state.Preferences, first, second, added);
        }

        private static void AssertWorkspaceOrder(ViewModels.ConfigureWorkspace configure, ViewModels.Preferences preferences, params ViewModels.Workspace[] expected)
        {
            Assert.Equal(expected, configure.Workspaces);
            Assert.Equal(expected, preferences.Workspaces);
        }

        private static ViewModels.RepositoryNode Repo(string name, string path) => new() { Id = path, Name = name, IsRepository = true };
        private static ViewModels.RepositoryNode Group(string name, params ViewModels.RepositoryNode[] nodes) => new()
        {
            Id = Guid.NewGuid().ToString("N"),
            Name = name,
            IsExpanded = true,
            SubNodes = nodes.ToList(),
        };
    }

    internal sealed class TestPreferencesScope : IDisposable
    {
        public ViewModels.Preferences Preferences { get; } = ViewModels.Preferences.Instance;

        public TestPreferencesScope()
        {
            var welcome = ViewModels.Welcome.Instance;
            _nodes = Preferences.RepositoryNodes;
            _workspaces = Preferences.Workspaces;
            _actions = Preferences.CustomActions;
            _filter = welcome.SearchFilter;
            Preferences.RepositoryNodes = [];
            Preferences.Workspaces = [new ViewModels.Workspace { Name = "Test", IsActive = true }];
            Preferences.CustomActions = [];
            welcome.ClearSearchFilter();
            welcome.Refresh();
        }

        public void Dispose()
        {
            Preferences.RepositoryNodes = _nodes;
            Preferences.Workspaces = _workspaces;
            Preferences.CustomActions = _actions;
            ViewModels.Welcome.Instance.SearchFilter = _filter;
            ViewModels.Welcome.Instance.Refresh();
        }

        private readonly List<ViewModels.RepositoryNode> _nodes;
        private readonly List<ViewModels.Workspace> _workspaces;
        private readonly AvaloniaList<Models.CustomAction> _actions;
        private readonly string _filter;
    }
}
