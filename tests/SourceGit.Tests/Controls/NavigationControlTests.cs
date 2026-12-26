using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;

using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Headless")]
    public class NavigationControlTests
    {
        [AvaloniaFact]
        public void GotoLineBar_PreviewsPositiveLinesClampsMaximumAndRejectsInvalidInput()
        {
            var bar = new Views.GotoLineBar { IsVisible = false };
            var previews = new List<int>();
            bar.Preview += (_, line) => previews.Add(line);
            var window = ControlTestHost.Create(bar);
            try
            {
                ControlTestHost.Show(window);
                bar.Open(12);
                ControlTestHost.Layout(window);
                var input = bar.FindControl<TextBox>("TxtLine")!;
                Assert.True(input.IsFocused);
                foreach (var text in new[] { "1", "12", "13", "0", "-1", "not a number", "2147483648" })
                {
                    input.SelectAll();
                    window.KeyTextInput(text);
                    ControlTestHost.Layout(window);
                }

                Assert.Equal(new[] { 1, 12, 12 }, previews);
                bar.Open(7);
                ControlTestHost.Layout(window);
                Assert.NotNull(input.Text);
                Assert.Empty(input.Text);
                window.KeyTextInput("8");
                ControlTestHost.Layout(window);
                Assert.Equal(new[] { 1, 12, 12, 7 }, previews);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTheory]
        [InlineData(Key.Enter)]
        [InlineData(Key.Escape)]
        public void GotoLineBar_EnterAndEscapeCloseAndRaiseClosed(Key key)
        {
            var bar = new Views.GotoLineBar { IsVisible = false };
            var closed = 0;
            bar.Closed += (_, _) => closed++;
            var window = ControlTestHost.Create(bar);
            try
            {
                ControlTestHost.Show(window);
                bar.Open(10);
                ControlTestHost.Layout(window);
                Assert.True(bar.IsVisible);

                ControlTestHost.Press(window, key);

                Assert.False(bar.IsVisible);
                Assert.Equal(1, closed);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void GotoLineBar_LosingFocusClosesWithoutSubmitting()
        {
            var bar = new Views.GotoLineBar { IsVisible = false };
            var button = new Button { Content = "Elsewhere" };
            var panel = new StackPanel();
            panel.Children.Add(bar);
            panel.Children.Add(button);
            var closed = 0;
            bar.Closed += (_, _) => closed++;
            var window = ControlTestHost.Create(panel);
            try
            {
                ControlTestHost.Show(window);
                bar.Open(10);
                ControlTestHost.Layout(window);
                Assert.True(bar.FindControl<TextBox>("TxtLine")!.IsFocused);

                Assert.True(button.Focus());
                ControlTestHost.Layout(window);

                Assert.False(bar.IsVisible);
                Assert.Equal(0, closed);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void DiffView_GotoLineTargetsNewSideAndClosesAfterContextReplacement()
        {
            var diff = new Models.TextDiff
            {
                MaxLineNumber = 23,
                Lines =
                [
                    new() { Type = Models.TextDiffLineType.Indicator, Content = "@@ -10,3 +20,4 @@" },
                    new() { Type = Models.TextDiffLineType.Normal, Content = "before", OldLineNumber = 10, NewLineNumber = 20 },
                    new() { Type = Models.TextDiffLineType.Deleted, Content = "removed", OldLineNumber = 11 },
                    new() { Type = Models.TextDiffLineType.Added, Content = "inserted one", NewLineNumber = 21 },
                    new() { Type = Models.TextDiffLineType.Added, Content = "inserted two", NewLineNumber = 22 },
                    new() { Type = Models.TextDiffLineType.Normal, Content = "after", OldLineNumber = 12, NewLineNumber = 23 },
                ],
            };
            var option = new Models.DiffOption(new Models.Change { Path = "example.txt" }, true);
            var view = new Views.TextDiffView { DataContext = new ViewModels.TwoSideTextDiff(option, diff) };
            var window = ControlTestHost.Create(view);
            try
            {
                ControlTestHost.Show(window);
                var presenters = view.GetVisualDescendants().OfType<Views.SingleSideTextDiffPresenter>().ToArray();
                var oldSide = presenters.Single(x => x.IsOld);
                var newSide = presenters.Single(x => !x.IsOld);
                oldSide.TextArea.Caret.Line = 2;
                view.ShowGotoLine();
                ControlTestHost.Layout(window);
                var bar = view.FindControl<Views.GotoLineBar>("GotoLineBar")!;
                Assert.True(bar.IsVisible);
                var input = bar.FindControl<TextBox>("TxtLine")!;
                // Line 19 is outside the visible hunk; the next available new line is 20.
                window.KeyTextInput("19");
                ControlTestHost.Layout(window);
                Assert.Equal(2, newSide.TextArea.Caret.Line);
                Assert.Equal(2, oldSide.TextArea.Caret.Line);

                input.SelectAll();
                window.KeyTextInput("22");
                ControlTestHost.Layout(window);

                Assert.Equal(4, newSide.TextArea.Caret.Line);
                Assert.Equal(2, oldSide.TextArea.Caret.Line);
                Assert.Equal(23, newSide.GetMaxNewLineNumber());

                view.DataContext = new ViewModels.CombinedTextDiff(option, diff);
                ControlTestHost.Layout(window);
                Assert.False(bar.IsVisible);
                view.ShowGotoLine();
                ControlTestHost.Layout(window);
                window.KeyTextInput("19");
                ControlTestHost.Layout(window);
                var combined = view.GetVisualDescendants().OfType<Views.CombinedTextDiffPresenter>().Single();
                Assert.Equal(2, combined.TextArea.Caret.Line);

                input.SelectAll();
                window.KeyTextInput("22");
                ControlTestHost.Layout(window);
                Assert.True(combined.TextArea.Caret.Line == 5, "Combined mode includes the deleted row before new line 22.");
                ControlTestHost.Press(window, Key.Escape);
                Assert.False(bar.IsVisible);
                Assert.True(combined.TextArea.IsFocused);

                view.DataContext = new ViewModels.CombinedTextDiff(option, new Models.TextDiff());
                ControlTestHost.Layout(window);
                view.ShowGotoLine();
                Assert.False(bar.IsVisible);
            }
            finally
            {
                window.Close();
            }
        }
    }
}
