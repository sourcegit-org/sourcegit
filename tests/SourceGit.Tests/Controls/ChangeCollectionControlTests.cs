using System.Collections;

using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Headless")]
    public class ChangeCollectionControlTests
    {
        [AvaloniaFact]
        public void ChangeView_SwitchesTreeGridListWithoutLosingSelectedChanges()
        {
            var changes = Changes("src/a.cs", "src/b.cs", "readme.md");
            var view = new Views.ChangeCollectionView
            {
                Changes = changes,
                Selection = new ViewModels.ChangeSelection(new[] { changes[0], changes[2] }),
            };
            var window = ControlTestHost.Create(view);
            try
            {
                ControlTestHost.Show(window);
                foreach (var mode in new[] { Models.ChangeViewMode.Tree, Models.ChangeViewMode.Grid, Models.ChangeViewMode.List, Models.ChangeViewMode.Tree })
                {
                    view.ViewMode = mode;
                    ControlTestHost.Layout(window);
                    var selected = mode switch
                    {
                        Models.ChangeViewMode.Tree => Assert.IsType<ViewModels.ChangeCollectionAsTree>(view.Content).SelectedRows.Select(x => x.Change),
                        Models.ChangeViewMode.Grid => Assert.IsType<ViewModels.ChangeCollectionAsGrid>(view.Content).SelectedChanges,
                        Models.ChangeViewMode.List => Assert.IsType<ViewModels.ChangeCollectionAsList>(view.Content).SelectedChanges,
                        _ => throw new Xunit.Sdk.XunitException("Expected a change collection for the selected mode."),
                    };
                    Assert.True(selected.OrderBy(change => change.Path, StringComparer.Ordinal)
                        .SequenceEqual(new[] { changes[0], changes[2] }.OrderBy(change => change.Path, StringComparer.Ordinal)), mode.ToString());
                    var displayed = view.Content switch
                    {
                        ViewModels.ChangeCollectionAsTree tree => tree.Rows.Where(x => !x.IsFolder).Select(x => x.Change),
                        ViewModels.ChangeCollectionAsGrid grid => grid.Changes,
                        ViewModels.ChangeCollectionAsList list => list.Changes,
                        _ => throw new Xunit.Sdk.XunitException("Expected all changes to remain displayed."),
                    };
                    Assert.Equal(changes.OrderBy(change => change.Path, StringComparer.Ordinal),
                        displayed.OrderBy(change => change.Path, StringComparer.Ordinal));
                    Assert.Equal(new[] { changes[0], changes[2] }.OrderBy(change => change.Path, StringComparer.Ordinal),
                        view.Selection.Changes.OrderBy(change => change.Path, StringComparer.Ordinal));
                    var container = view.GetVisualDescendants().OfType<Views.ChangeCollectionContainer>().Single();
                    Assert.NotNull(container.SelectedItems);
                    Assert.Equal(2, container.SelectedItems.Count);
                }

                view.Selection = new ViewModels.ChangeSelection(null);
                ControlTestHost.Layout(window);
                Assert.Empty(((ViewModels.ChangeCollectionAsTree)view.Content!).SelectedRows);
                var clearedSelection = view.GetVisualDescendants().OfType<Views.ChangeCollectionContainer>().Single().SelectedItems;
                Assert.NotNull(clearedSelection);
                Assert.Empty(clearedSelection);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void ChangeView_RefreshPreservesCollapsedFoldersAndEmptyInputClearsContent()
        {
            var view = new Views.ChangeCollectionView { Changes = Changes("src/nested/a.cs", "src/b.cs", "readme.md") };
            var original = (ViewModels.ChangeCollectionAsTree)view.Content!;
            var nested = original.Rows.Single(x => x.FullPath == "src/nested");
            view.ToggleNodeIsExpanded(nested);

            view.Changes = Changes("src/nested/a.cs", "src/nested/new.cs", "src/b.cs", "readme.md");

            var updated = (ViewModels.ChangeCollectionAsTree)view.Content!;
            Assert.Equal(new[] { "src", "src/nested", "src/b.cs", "readme.md" }, updated.Rows.Select(x => x.FullPath));
            Assert.False(updated.Rows.Single(x => x.FullPath == "src/nested").IsExpanded);
            Assert.Equal(new[] { "src/nested/a.cs", "src/nested/new.cs" }, updated.Tree[0].Children[0].Children.Select(x => x.FullPath));
            view.Changes = [];
            Assert.Null(view.Content);
        }

        [AvaloniaFact]
        public void ChangeTree_ArrowKeysExpandAndNavigateParentsWithoutLosingSelection()
        {
            var view = new Views.ChangeCollectionView { Changes = Changes("src/a.cs", "src/b.cs", "readme.md") };
            var tree = (ViewModels.ChangeCollectionAsTree)view.Content!;
            var folder = tree.Tree[0];
            view.ToggleNodeIsExpanded(folder);
            var window = ControlTestHost.Create(view);
            try
            {
                ControlTestHost.Show(window);
                var list = view.GetVisualDescendants().OfType<Views.ChangeCollectionContainer>().Single();
                list.SelectedItem = folder;
                Assert.True(list.Focus());

                ControlTestHost.Press(window, Key.Right);
                Assert.True(folder.IsExpanded);
                Assert.Equal(new[] { "src", "src/a.cs", "src/b.cs", "readme.md" }, tree.Rows.Select(x => x.FullPath));
                Assert.Same(folder, list.SelectedItem);
                ControlTestHost.Press(window, Key.Right);
                Assert.Same(folder.Children[0], list.SelectedItem);
                Assert.Equal(new[] { folder.Children[0].Change }, view.Selection.Changes);
                ControlTestHost.Press(window, Key.Left);
                Assert.Same(folder, list.SelectedItem);
                Assert.True(view.Selection.IsSingleFolder);
                Assert.Equal("src", view.Selection.SingleFolderPath);
                ControlTestHost.Press(window, Key.Left);
                Assert.False(folder.IsExpanded);
                Assert.Equal(new[] { "src", "readme.md" }, tree.Rows.Select(x => x.FullPath));
                Assert.Same(folder, list.SelectedItem);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTheory]
        [InlineData(Models.ChangeViewMode.Tree)]
        [InlineData(Models.ChangeViewMode.Grid)]
        [InlineData(Models.ChangeViewMode.List)]
        public void ChangeView_NextChangeSkipsRemovedSelectionAndWrapsAtEnd(Models.ChangeViewMode mode)
        {
            var changes = Changes("a", "b", "c", "d");
            var view = new Views.ChangeCollectionView { ViewMode = mode, Changes = changes };
            Assert.Same(changes[0], view.GetNextChangeWithoutSelection());
            view.Selection = new ViewModels.ChangeSelection(new[] { changes[1], changes[2] });
            Assert.Same(changes[3], view.GetNextChangeWithoutSelection());
            view.Selection = new ViewModels.ChangeSelection(new[] { changes[3] });
            Assert.Same(changes[0], view.GetNextChangeWithoutSelection());
            view.Selection = new ViewModels.ChangeSelection(changes);
            Assert.Null(view.GetNextChangeWithoutSelection());
            view.Changes = [];
            view.Selection = new ViewModels.ChangeSelection(null);
            Assert.Null(view.GetNextChangeWithoutSelection());
        }

        [AvaloniaFact]
        public void ChangeView_NextChangeRetainsSelectedConflicts()
        {
            var changes = Changes("a", "conflict", "z");
            changes[1].WorkTree = Models.ChangeState.Conflicted;
            var view = new Views.ChangeCollectionView
            {
                Changes = changes,
                Selection = new ViewModels.ChangeSelection(new ArrayList { changes[0], changes[1] }),
            };

            Assert.Same(changes[1], view.GetNextChangeWithoutSelection());
        }

        private static List<Models.Change> Changes(params string[] paths) =>
            paths.Select(path => new Models.Change { Path = path, WorkTree = Models.ChangeState.Modified }).ToList();
    }

    internal static class ControlTestHost
    {
        public static Views.ChromelessWindow Create(Control content) => new() { Width = 800, Height = 500, Content = content };

        public static void Show(Window window)
        {
            window.Show();
            Layout(window);
        }

        public static void Layout(Window window)
        {
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
            window.UpdateLayout();
        }

        public static void Press(Window window, Key key)
        {
            window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
            window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);
            Layout(window);
        }
    }
}
