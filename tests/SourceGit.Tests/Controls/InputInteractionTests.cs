using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.Input.Platform;
using Avalonia.Input.Raw;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Headless")]
    public class InputInteractionTests
    {
        [AvaloniaFact]
        public async Task BranchName_PasteNormalizesWhitespaceAndPreservesUnicode()
        {
            var textBox = new Views.BranchOrTagNameTextBox();
            var window = ControlTestHost.Create(textBox);
            try
            {
                ControlTestHost.Show(window);
                Assert.True(textBox.Focus());
                var clipboard = window.Clipboard;
                Assert.NotNull(clipboard);

                await Views.ControlExtensions.CopyTextAsync(textBox, "feature/Avalonia 12\t迁移");
                Assert.Equal("feature/Avalonia 12\t迁移", await clipboard!.TryGetTextAsync());

                textBox.Paste();
                await Dispatcher.UIThread.InvokeAsync(() => { }, DispatcherPriority.Background);
                ControlTestHost.Layout(window);

                Assert.Equal("feature/Avalonia-12-迁移", textBox.Text);
            }
            finally
            {
                try
                {
                    if (window.Clipboard is { } clipboard)
                        await clipboard.ClearAsync();
                }
                finally
                {
                    window.Close();
                }
            }
        }

        [AvaloniaTheory]
        [InlineData(true, TestDisplayName = "Welcome_DragOverDistinguishesRepositoryPayloadFromPlainText_RepositoryPayload", Label = "")]
        [InlineData(false, TestDisplayName = "Welcome_DragOverDistinguishesRepositoryPayloadFromPlainText_OrdinaryTextPayload", Label = "")]
        public void Welcome_DragOverDistinguishesRepositoryPayloadFromPlainText(bool repositoryPayload)
        {
            using var state = new TestPreferencesScope();
            var checkRepositoryStatus = state.Preferences.CheckRepositoryStatusOnWelcome;
            var welcome = new Views.Welcome { DataContext = ViewModels.Welcome.Instance };
            var window = ControlTestHost.Create(welcome);
            window.Width = 1000;
            window.Height = 600;
            try
            {
                state.Preferences.CheckRepositoryStatusOnWelcome = false;
                ControlTestHost.Show(window);
                var target = welcome.FindControl<ListBox>("TreeContainer");
                Assert.NotNull(target);
                Assert.True(target!.Bounds.Width > 20);
                Assert.True(target.Bounds.Height > 20);
                var point = target.TranslatePoint(new Point(10, 10), window);
                Assert.NotNull(point);

                using var data = new DataTransfer();
                var format = repositoryPayload
                    ? DataFormat.CreateStringApplicationFormat("sourcegit-dnd-repo-node")
                    : DataFormat.Text;
                data.Add(DataTransferItem.Create(format, "test-repository"));
                DragDropEffects? observedEffect = null;
                bool? observedHandled = null;
                window.AddHandler(DragDrop.DragOverEvent, (_, args) =>
                {
                    observedEffect = args.DragEffects;
                    observedHandled = args.Handled;
                }, RoutingStrategies.Bubble, handledEventsToo: true);

                try
                {
                    window.DragDrop(point!.Value, RawDragEventType.DragEnter, data, DragDropEffects.Move);
                    observedEffect = null;
                    observedHandled = null;
                    window.DragDrop(point.Value, RawDragEventType.DragOver, data, DragDropEffects.Move);

                    Assert.Equal(repositoryPayload ? DragDropEffects.Move : DragDropEffects.None, observedEffect);
                    Assert.True(observedHandled);
                }
                finally
                {
                    window.DragDrop(point!.Value, RawDragEventType.DragLeave, data, DragDropEffects.None);
                }
            }
            finally
            {
                try
                {
                    window.Close();
                }
                finally
                {
                    // Restore before the scope restores repository nodes, avoiding status commands.
                    state.Preferences.CheckRepositoryStatusOnWelcome = checkRepositoryStatus;
                }
            }
        }

        [AvaloniaTheory]
        [InlineData(PhysicalKey.Enter, RawInputModifiers.None, TestDisplayName = "ListBox_ActionKeysPreserveMultipleSelectionAndBubble_Enter", Label = "")]
        [InlineData(PhysicalKey.Space, RawInputModifiers.None, TestDisplayName = "ListBox_ActionKeysPreserveMultipleSelectionAndBubble_Space", Label = "")]
        [InlineData(PhysicalKey.Space, RawInputModifiers.Control, TestDisplayName = "ListBox_ActionKeysPreserveMultipleSelectionAndBubble_ControlSpace", Label = "")]
        public void ListBox_ActionKeysPreserveMultipleSelectionAndBubble(PhysicalKey key, RawInputModifiers modifiers)
        {
            var list = new Views.ListBoxEx
            {
                ItemsSource = new[] { "first", "second", "third" },
                SelectionMode = SelectionMode.Multiple,
            };
            var window = ControlTestHost.Create(list);
            try
            {
                ControlTestHost.Show(window);
                list.Selection.Select(0);
                list.Selection.Select(1);
                var second = list.ContainerFromIndex(1);
                Assert.NotNull(second);
                Assert.True(second!.Focus());
                Assert.Equal(new[] { "first", "second" }, list.SelectedItems!.Cast<string>().Order(StringComparer.Ordinal));
                var expectedKey = key == PhysicalKey.Enter ? Key.Enter : Key.Space;
                var expectedModifiers = modifiers == RawInputModifiers.Control ? KeyModifiers.Control : KeyModifiers.None;
                var parentReceivedKey = 0;
                window.AddHandler(InputElement.KeyDownEvent, (_, args) =>
                {
                    if (args.Key == expectedKey && args.KeyModifiers == expectedModifiers)
                        parentReceivedKey++;
                }, RoutingStrategies.Bubble);

                window.KeyPressQwerty(key, modifiers);
                window.KeyReleaseQwerty(key, modifiers);

                Assert.Equal(new[] { "first", "second" }, list.SelectedItems!.Cast<string>().Order(StringComparer.Ordinal));
                Assert.True(parentReceivedKey == 1, "SourceGit's parent actions must receive the key without changing the existing multiselection.");
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void CommitMessageEditor_FocusedSaveButtonSavesOnSpace()
        {
            var applied = new List<string>();
            var window = new Views.CommitMessageEditor();
            window.AsBuiltin(string.Empty, "feat: improve", applied.Add);
            var closed = false;
            window.Closed += (_, _) => closed = true;
            try
            {
                ControlTestHost.Show(window);
                var editor = window.GetVisualDescendants().OfType<Views.CommitMessageTextBox>().Single();
                Assert.Equal("feat: improve", editor.Text);
                Assert.True(editor.Focus());
                editor.CaretIndex = editor.Text!.Length;
                window.KeyTextInput(" diff navigation");
                Assert.Equal("feat: improve diff navigation", editor.Text);
                var save = window.GetVisualDescendants().OfType<Button>().Single(button => button.Classes.Contains("primary"));
                Assert.True(save.Focus());
                Assert.True(save.IsFocused);
                Assert.Empty(applied);
                Assert.False(closed);

                window.KeyPressQwerty(PhysicalKey.Space, RawInputModifiers.None);
                window.KeyReleaseQwerty(PhysicalKey.Space, RawInputModifiers.None);

                Assert.Equal(new[] { "feat: improve diff navigation" }, applied);
                Assert.True(closed);
                Assert.False(window.IsVisible);
            }
            finally
            {
                window.Close();
            }
        }
    }
}
