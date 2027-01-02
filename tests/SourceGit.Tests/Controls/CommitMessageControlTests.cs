using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Input;
using Avalonia.VisualTree;

using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Headless")]
    public class CommitMessageControlTests
    {
        [AvaloniaTheory]
        [InlineData("", 0, 5, false, TestDisplayName = "CommitMessage_SubjectUsesFirstParagraphAndWarnsOnlyAboveGuide_Empty", Label = "")]
        [InlineData(" \r\n\t", 0, 5, false, TestDisplayName = "CommitMessage_SubjectUsesFirstParagraphAndWarnsOnlyAboveGuide_Whitespace", Label = "")]
        [InlineData("Alpha   ", 5, 5, false, TestDisplayName = "CommitMessage_SubjectUsesFirstParagraphAndWarnsOnlyAboveGuide_TrailingWhitespace", Label = "")]
        [InlineData("Alpha\nBeta\n\nbody ignored", 10, 10, false, TestDisplayName = "CommitMessage_SubjectUsesFirstParagraphAndWarnsOnlyAboveGuide_MultilineParagraph", Label = "")]
        [InlineData(" \r\nAlpha \r\nBeta\t\r\n \r\nignored", 10, 10, false, TestDisplayName = "CommitMessage_SubjectUsesFirstParagraphAndWarnsOnlyAboveGuide_Crlf", Label = "")]
        [InlineData("1234", 4, 5, false, TestDisplayName = "CommitMessage_SubjectUsesFirstParagraphAndWarnsOnlyAboveGuide_BelowLimit", Label = "")]
        [InlineData("12345", 5, 5, false, TestDisplayName = "CommitMessage_SubjectUsesFirstParagraphAndWarnsOnlyAboveGuide_AtLimit", Label = "")]
        [InlineData("123456", 6, 5, true, TestDisplayName = "CommitMessage_SubjectUsesFirstParagraphAndWarnsOnlyAboveGuide_AboveLimit", Label = "")]
        public void CommitMessage_SubjectUsesFirstParagraphAndWarnsOnlyAboveGuide(string text, int length, int guide, bool warn)
        {
            var editor = new Views.CommitMessageTextBox { SubjectGuideLength = guide, Text = text };

            Assert.Equal(length, editor.SubjectLength);
            Assert.Equal(warn, editor.WarnSubjectLength);
            if (length > 0)
            {
                editor.SubjectGuideLength = length - 1;
                Assert.True(editor.WarnSubjectLength);
                editor.SubjectGuideLength = length;
                Assert.False(editor.WarnSubjectLength);
                editor.Text = string.Empty;
                Assert.Equal(0, editor.SubjectLength);
                Assert.False(editor.WarnSubjectLength);
            }
        }

        [AvaloniaTheory]
        [InlineData(Key.Tab)]
        [InlineData(Key.Enter)]
        public void CommitMessage_TrailerCompletionReplacesOnlyBodyPrefixAndMovesCaret(Key acceptKey)
        {
            var editor = new Views.CommitMessageTextBox { SubjectGuideLength = 72 };
            var window = ControlTestHost.Create(editor);
            try
            {
                ControlTestHost.Show(window);
                Assert.True(editor.Focus());
                editor.Text = "Subject\n\n";
                editor.CaretIndex = editor.Text.Length;
                window.KeyTextInput("S");
                ControlTestHost.Layout(window);
                Assert.True(editor.Suggestions is null, "A single letter is below the trailer suggestion threshold.");
                window.KeyTextInput("i");
                ControlTestHost.Layout(window);
                Assert.NotNull(editor.Suggestions);
                Assert.Equal(new[] { "Signed-off-by: " }, editor.Suggestions.Select(x => x.Text));

                ControlTestHost.Press(window, acceptKey);

                Assert.Equal("Subject\n\nSigned-off-by: ", editor.Text);
                Assert.Equal(24, editor.CaretIndex);
                Assert.Null(editor.Suggestions);

                editor.Text = "Si";
                editor.CaretIndex = editor.Text.Length;
                Assert.True(editor.Suggestions is null, "A subject prefix is not a trailer.");
                editor.Text = "Subject\n\nAlready Si";
                editor.CaretIndex = editor.Text.Length;
                Assert.True(editor.Suggestions is null, "A word inside a body line is not a trailer prefix.");
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTheory]
        [InlineData(Key.Tab, TestDisplayName = "CommitMessage_TrailerCompletionAcceptsHighlightedSuggestion_Tab", Label = "")]
        [InlineData(Key.Enter, TestDisplayName = "CommitMessage_TrailerCompletionAcceptsHighlightedSuggestion_Enter", Label = "")]
        public void CommitMessage_TrailerCompletionAcceptsHighlightedSuggestion(Key acceptKey)
        {
            var editor = new Views.CommitMessageTextBox();
            var window = ControlTestHost.Create(editor);
            try
            {
                ControlTestHost.Show(window);
                Assert.True(editor.Focus());
                editor.Text = "Subject\n\n";
                editor.CaretIndex = editor.Text.Length;
                window.KeyTextInput("Re");
                ControlTestHost.Layout(window);
                Assert.Equal(new[] { "Reference-to: ", "Refs: ", "Reviewed-by: " }, editor.Suggestions.Select(x => x.Text));
                ControlTestHost.Press(window, Key.Down);
                Assert.Equal(1, editor.SelectedSuggestionIndex);

                ControlTestHost.Press(window, acceptKey);

                Assert.Equal("Subject\n\nRefs: ", editor.Text);
                Assert.Equal(15, editor.CaretIndex);
                Assert.Null(editor.Suggestions);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void CommitMessage_TrailerKeysWrapAndEscapeClearsWithoutChangingText()
        {
            var editor = new Views.CommitMessageTextBox();
            var window = ControlTestHost.Create(editor);
            try
            {
                ControlTestHost.Show(window);
                Assert.True(editor.Focus());
                editor.Text = "Subject\n\n";
                editor.CaretIndex = editor.Text.Length;
                window.KeyTextInput("Re");
                ControlTestHost.Layout(window);
                Assert.Equal(new[] { "Reference-to: ", "Refs: ", "Reviewed-by: " }, editor.Suggestions.Select(x => x.Text));
                Assert.Equal(0, editor.SelectedSuggestionIndex);

                ControlTestHost.Press(window, Key.Up);
                Assert.Equal(2, editor.SelectedSuggestionIndex);
                ControlTestHost.Press(window, Key.Down);
                Assert.Equal(0, editor.SelectedSuggestionIndex);
                ControlTestHost.Press(window, Key.Down);
                Assert.Equal(1, editor.SelectedSuggestionIndex);
                ControlTestHost.Press(window, Key.Escape);
                Assert.Null(editor.Suggestions);
                Assert.Equal("Subject\n\nRe", editor.Text);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void CommitMessage_SuggestionPreservesSuffixAndIgnoresStaleRange()
        {
            var editor = new TextBox { Text = "left<old>right", CaretIndex = 0 };
            var suggestion = new Views.CommitMessageTextBoxSuggestion(editor, "replacement", 5, 3);

            suggestion.Use();

            Assert.Equal("left<replacement>right", editor.Text);
            Assert.Equal(16, editor.CaretIndex);
            new Views.CommitMessageTextBoxSuggestion(editor, "ignored", 100, 2).Use();
            Assert.Equal("left<replacement>right", editor.Text);
            Assert.Equal(16, editor.CaretIndex);
        }

        [AvaloniaTheory]
        [InlineData(true, TestDisplayName = "CommitMessageEditor_BuiltinSaveAppliesMessageAndCancelLeavesCallerUntouched_Save", Label = "")]
        [InlineData(false, TestDisplayName = "CommitMessageEditor_BuiltinSaveAppliesMessageAndCancelLeavesCallerUntouched_Cancel", Label = "")]
        public void CommitMessageEditor_BuiltinSaveAppliesMessageAndCancelLeavesCallerUntouched(bool save)
        {
            var applied = new List<string>();
            var window = new Views.CommitMessageEditor();
            window.AsBuiltin("custom-types.json", "initial summary", applied.Add);
            var closed = false;
            window.Closed += (_, _) => closed = true;
            try
            {
                ControlTestHost.Show(window);
                var editor = window.GetVisualDescendants().OfType<Views.CommitMessageTextBox>().Single();
                Assert.Equal("initial summary", editor.Text);
                Assert.Equal("custom-types.json", window.ConventionalTypesOverride);
                Assert.True(editor.Focus());
                editor.SelectAll();
                window.KeyTextInput("updated summary\n\nbody");
                ControlTestHost.Layout(window);
                Assert.Equal("updated summary\n\nbody", window.FindControl<Views.CommitMessageToolBox>("Editor")!.CommitMessage);

                var button = window.GetVisualDescendants().OfType<Button>().Single(x => save ? x.Classes.Contains("primary") : x.HotKey?.Key == Key.Escape);
                var point = button.TranslatePoint(new Point(button.Bounds.Width / 2, button.Bounds.Height / 2), window);
                Assert.NotNull(point);
                window.MouseDown(point!.Value, MouseButton.Left);
                window.MouseUp(point.Value, MouseButton.Left);

                Assert.True(closed);
                Assert.Equal(save ? new[] { "updated summary\n\nbody" } : Array.Empty<string>(), applied);
            }
            finally
            {
                window.Close();
            }
        }
    }
}
