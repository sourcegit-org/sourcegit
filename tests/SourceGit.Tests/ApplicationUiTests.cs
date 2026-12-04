using System.Diagnostics;

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Headless")]
    public class ApplicationUiTests
    {
        [AvaloniaTheory]
        [InlineData(false)]
        [InlineData(true)]
        public void WindowTemplatesRenderContentAndOverlayPopups(bool customFrame)
        {
            var target = new TextBlock { Text = "SourceGit UI smoke test" };
            var popupContent = new TextBlock { Text = "Popup content" };
            var popup = new Popup
            {
                PlacementTarget = target,
                Child = popupContent,
                ShouldUseOverlayLayer = true,
            };
            var panel = new StackPanel();
            panel.Children.Add(target);
            panel.Children.Add(popup);
            var window = CreateWindow(panel);
            window.Classes.Set("custom_window_frame", customFrame);

            try
            {
                ShowAndLayout(window);
                Assert.True(target.Bounds.Width > 0);
                Assert.True(target.Bounds.Height > 0);

                popup.IsOpen = true;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                Assert.True(popup.IsUsingOverlayLayer);
                Assert.Same(window, TopLevel.GetTopLevel(popupContent));
                Assert.True(popupContent.Bounds.Width > 0);
                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                Assert.True(frame!.PixelSize.Width > 0);
                SaveScreenshot(frame, customFrame ? "window-custom.png" : "window-default.png");
            }
            finally
            {
                popup.IsOpen = false;
                window.Close();
            }
        }

        [AvaloniaTheory]
        [InlineData("BtnYes", true)]
        [InlineData("BtnNo", false)]
        public async Task ConfirmationDialogReturnsTheClickedChoice(string buttonName, bool expected)
        {
            var owner = CreateWindow(new TextBlock { Text = "Owner" });
            var dialog = new Views.Confirm();
            try
            {
                ShowAndLayout(owner);
                dialog.SetData("Continue operation?", Models.ConfirmButtonType.YesNo);
                var result = dialog.ShowDialog<bool>(owner);
                dialog.UpdateLayout();
                Dispatcher.UIThread.RunJobs();

                Assert.Equal("Continue operation?", dialog.FindControl<TextBlock>("Message")!.Text);
                var button = dialog.FindControl<Button>(buttonName)!;
                var center = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), dialog);
                Assert.NotNull(center);
                dialog.MouseDown(center!.Value, MouseButton.Left);
                dialog.MouseUp(center.Value, MouseButton.Left);

                Assert.Equal(expected, await result.WaitAsync(TimeSpan.FromSeconds(5)));
            }
            finally
            {
                dialog.Close();
                owner.Close();
            }
        }

        [AvaloniaTheory]
        [InlineData(Key.Enter)]
        [InlineData(Key.Space)]
        public void ListActionsDoNotChangeSelectionBeforeTheParentHandlesTheKey(Key key)
        {
            var list = new Views.ListBoxEx
            {
                ItemsSource = new[] { "first", "second", "third" },
                SelectionMode = SelectionMode.Multiple,
            };
            var window = CreateWindow(list);
            try
            {
                ShowAndLayout(window);
                var second = list.ContainerFromIndex(1)!;
                Assert.True(second.Focus());
                list.SelectedIndex = 0;
                var parentReceivedKey = false;
                window.AddHandler(InputElement.KeyDownEvent, (_, e) =>
                {
                    if (e.Key == key)
                        parentReceivedKey = true;
                }, RoutingStrategies.Bubble);

                window.KeyPress(key, RawInputModifiers.None, PhysicalKey.None, null);
                window.KeyRelease(key, RawInputModifiers.None, PhysicalKey.None, null);

                Assert.Equal(new[] { "first" }, list.SelectedItems!.Cast<string>().Order(StringComparer.Ordinal));
                Assert.True(parentReceivedKey, "SourceGit's parent actions must receive Enter and Space.");
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void ListArrowNavigationAndShiftSelectionStillWork()
        {
            var list = new Views.ListBoxEx
            {
                ItemsSource = new[] { "first", "second", "third" },
                SelectionMode = SelectionMode.Multiple,
            };
            var window = CreateWindow(list);
            try
            {
                ShowAndLayout(window);
                list.SelectedIndex = 0;
                list.ContainerFromIndex(0)!.Focus();
                window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.None);
                Assert.Equal("second", list.SelectedItem);

                window.KeyPressQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
                window.KeyReleaseQwerty(PhysicalKey.ArrowDown, RawInputModifiers.Shift);
                Assert.Equal(new[] { "second", "third" }, list.SelectedItems!.Cast<string>().Order(StringComparer.Ordinal));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void CompiledBranchNameBindingPropagatesValidationAndRecovery()
        {
            var repository = CreateRepositoryDirectory();
            var viewModel = new ViewModels.CreateBranch(repository, new Models.Branch
            {
                Name = "main",
                FullName = "refs/heads/main",
                Head = new string('1', 40),
                IsLocal = true,
            });
            var view = new Views.CreateBranch { DataContext = viewModel };
            var window = CreateWindow(view);
            try
            {
                ShowAndLayout(window);
                var textBox = view.GetVisualDescendants().OfType<Views.BranchOrTagNameTextBox>().Single();
                Assert.True(textBox.Focus());
                window.KeyTextInput("invalid..name");
                Dispatcher.UIThread.RunJobs();

                Assert.Equal("invalid..name", viewModel.Name);
                Assert.True(viewModel.HasErrors);
                Assert.True(DataValidationErrors.GetHasErrors(textBox));

                textBox.SelectAll();
                window.KeyTextInput("feature/new branch");
                Dispatcher.UIThread.RunJobs();

                Assert.Equal("feature/new-branch", viewModel.Name);
                Assert.False(viewModel.HasErrors);
                Assert.False(DataValidationErrors.GetHasErrors(textBox));
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void RevisionEditorLoadsAndShapesTextWhileRemainingReadOnly()
        {
            const string text = "class Example\n{\n    string Name = \"Hello\";\n}\n";
            var editor = new Views.RevisionTextFileView
            {
                DataContext = new Models.RevisionTextFile { FileName = "Example.cs", Content = text },
            };
            var window = CreateWindow(editor);
            try
            {
                ShowAndLayout(window);
                editor.TextArea.TextView.EnsureVisualLines();
                Assert.Equal(text, editor.Text);
                Assert.NotEmpty(editor.TextArea.TextView.VisualLines);
                Assert.True(editor.TextArea.Focus());
                window.KeyTextInput("must not replace the revision");
                Assert.Equal(text, editor.Text);

                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                SaveScreenshot(frame!, "revision-editor.png");
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void DiffScrollBindingTracksTheCurrentContextInBothDirections()
        {
            var diff = new Models.TextDiff
            {
                Lines = Enumerable.Range(1, 120).Select(line => new Models.TextDiffLine
                {
                    Type = Models.TextDiffLineType.Normal,
                    Content = $"Line {line}",
                    OldLineNumber = line,
                    NewLineNumber = line,
                }).ToList(),
                MaxLineNumber = 120,
            };
            var option = new Models.DiffOption(new Models.Change { Path = "example.txt" }, true);
            var firstContext = new ViewModels.CombinedTextDiff(option, diff);
            var view = new Views.TextDiffView { DataContext = firstContext };
            var window = CreateWindow(view);
            try
            {
                ShowAndLayout(window);
                var editor = view.GetVisualDescendants().OfType<Views.CombinedTextDiffPresenter>().Single();
                var scroll = editor.GetVisualDescendants().OfType<ScrollViewer>().Single();
                firstContext.ScrollOffset = new Vector(0, 100);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(100, scroll.Offset.Y, tolerance: 1);

                scroll.SetCurrentValue(ScrollViewer.OffsetProperty, new Vector(0, 200));
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(200, firstContext.ScrollOffset.Y, tolerance: 1);

                var nextContext = new ViewModels.CombinedTextDiff(option, diff);
                view.DataContext = nextContext;
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                editor = view.GetVisualDescendants().OfType<Views.CombinedTextDiffPresenter>().Single();
                scroll = editor.GetVisualDescendants().OfType<ScrollViewer>().Single();
                nextContext.ScrollOffset = new Vector(0, 140);
                window.UpdateLayout();
                Dispatcher.UIThread.RunJobs();
                Assert.Equal(140, scroll.Offset.Y, tolerance: 1);

                firstContext.ScrollOffset = new Vector(0, 300);
                Dispatcher.UIThread.RunJobs();
                Assert.True(Math.Abs(scroll.Offset.Y - 140) <= 1, "The old context must no longer drive this editor.");

                using var frame = window.CaptureRenderedFrame();
                Assert.NotNull(frame);
                SaveScreenshot(frame!, "diff-editor.png");
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTheory]
        [InlineData(false)]
        [InlineData(true)]
        public async Task BranchDescriptionSurvivesNativeAndOverlayPopupHosts(bool overlay)
        {
            var repository = CreateRepositoryDirectory();
            await RunGit(repository.FullPath, "init", "--quiet");
            await RunGit(repository.FullPath, "config", "branch.main.description", "Main branch description");
            var branch = new Models.Branch
            {
                Name = "main",
                FullName = "refs/heads/main",
                IsLocal = true,
                Head = new string('1', 40),
            };
            var tree = new Views.BranchTree
            {
                DataContext = repository,
                Nodes = [ViewModels.BranchTreeNode.Create("main", "refs/heads/main", branch, 0)],
            };
            var description = new Views.BranchTreeNodeDescription { DataContext = branch };
            var popup = new Popup { Child = description, ShouldUseOverlayLayer = overlay };
            var panel = new Grid();
            panel.Children.Add(tree);
            panel.Children.Add(popup);
            var window = CreateWindow(panel);
            try
            {
                ShowAndLayout(window);
                popup.PlacementTarget = tree.GetVisualDescendants().OfType<Border>()
                    .Single(border => ReferenceEquals(ToolTip.GetTip(border), branch));
                popup.IsOpen = true;
                window.UpdateLayout();

                await WaitUntil(() => description.IsVisible);

                Assert.Equal("Main branch description", description.Text);
                Assert.Equal(overlay, popup.IsUsingOverlayLayer);
            }
            finally
            {
                popup.IsOpen = false;
                window.Close();
            }
        }

        private static Views.ChromelessWindow CreateWindow(Control content)
        {
            return new Views.ChromelessWindow { Width = 800, Height = 500, Content = content };
        }

        private static void ShowAndLayout(Window window)
        {
            window.Show();
            window.UpdateLayout();
            Dispatcher.UIThread.RunJobs();
        }

        private static ViewModels.Repository CreateRepositoryDirectory()
        {
            var path = Path.Combine(TestAppBuilder.TemporaryDirectory, Guid.NewGuid().ToString("N"));
            var gitDir = Path.Combine(path, ".git");
            Directory.CreateDirectory(gitDir);
            return new ViewModels.Repository(false, path, gitDir);
        }

        private static async Task RunGit(string directory, params string[] arguments)
        {
            var startInfo = new ProcessStartInfo(Native.OS.GitExecutable)
            {
                WorkingDirectory = directory,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true,
            };
            foreach (var argument in arguments)
                startInfo.ArgumentList.Add(argument);
            using var process = Process.Start(startInfo)!;
            var error = process.StandardError.ReadToEndAsync();
            var output = process.StandardOutput.ReadToEndAsync();
            await process.WaitForExitAsync();
            Assert.True(process.ExitCode == 0, await error);
            await output;
        }

        private static async Task WaitUntil(Func<bool> condition)
        {
            var timeout = Stopwatch.StartNew();
            while (!condition() && timeout.Elapsed < TimeSpan.FromSeconds(5))
                await Task.Delay(10);
            Assert.True(condition(), "The asynchronous UI update did not complete.");
        }

        private static void SaveScreenshot(Bitmap frame, string name)
        {
            var directory = Path.Combine(AppContext.BaseDirectory, "TestScreenshots");
            Directory.CreateDirectory(directory);
            var path = Path.Combine(directory, name);
            frame.Save(path, PngBitmapEncoderOptions.Default);
            TestContext.Current.AddAttachment(name, File.ReadAllBytes(path), "image/png");
        }
    }
}
