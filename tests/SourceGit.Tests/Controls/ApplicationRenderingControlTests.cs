using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Headless.XUnit;
using Avalonia.Media;
using Avalonia.Styling;
using Avalonia.VisualTree;

using Xunit;

namespace SourceGit.Tests
{
    [Trait("Category", "Headless")]
    public class ApplicationRenderingControlTests
    {
        [AvaloniaTheory]
        [InlineData("Light", "#FFFFFFFF", TestDisplayName = "Welcome_Theme_RendersLocalizedSearchAndEmbeddedFonts_Light", Label = "")]
        [InlineData("Dark", "#FF1C1C1C", TestDisplayName = "Welcome_Theme_RendersLocalizedSearchAndEmbeddedFonts_Dark", Label = "")]
        public void Welcome_Theme_RendersLocalizedSearchAndEmbeddedFonts(string themeName, string contentsColor)
        {
            using var state = new TestPreferencesScope();
            var app = (App)Application.Current!;
            var previousTheme = app.RequestedThemeVariant;
            var previousStatusChecks = state.Preferences.CheckRepositoryStatusOnWelcome;
            var theme = themeName == "Light" ? ThemeVariant.Light : ThemeVariant.Dark;
            var welcome = new Views.Welcome { DataContext = ViewModels.Welcome.Instance };
            var window = CreateWindow(welcome);
            try
            {
                state.Preferences.CheckRepositoryStatusOnWelcome = false;
                app.RequestedThemeVariant = theme;
                ControlTestHost.Show(window);
                AssertRendered(window);

                Assert.Equal(theme, welcome.ActualThemeVariant);
                Assert.True(app.TryGetResource("Brush.Contents", theme, out var contentsBrush));
                Assert.IsAssignableFrom<ISolidColorBrush>(contentsBrush);
                Assert.Equal(Color.Parse(contentsColor), ((ISolidColorBrush)contentsBrush!).Color);

                var search = welcome.FindControl<TextBox>("SearchBox");
                Assert.NotNull(search);
                Assert.True(search!.Bounds.Width > 0);
                Assert.True(search.Bounds.Height > 0);
                Assert.IsAssignableFrom<ISolidColorBrush>(search.Background);
                Assert.Equal(Color.Parse(contentsColor), ((ISolidColorBrush)search.Background!).Color);
                Assert.Equal(LocalizedText("Welcome.Search"), search.PlaceholderText);

                AssertEmbeddedFont(app, theme, "Fonts.Default", "Inter");
                AssertEmbeddedFont(app, theme, "Fonts.Monospace", "JetBrains Mono NL");
            }
            finally
            {
                try
                {
                    window.Close();
                }
                finally
                {
                    app.RequestedThemeVariant = previousTheme;
                    // Restoring this flag can start status checks. Keep the scoped
                    // repository list empty until after the flag has been restored.
                    state.Preferences.CheckRepositoryStatusOnWelcome = previousStatusChecks;
                }
            }
        }

        [AvaloniaTheory]
        [InlineData(Models.ConfirmButtonType.YesNo, "Yes", "No", TestDisplayName = "Confirmation_ButtonMode_RendersLocalizedLabelsAndCaptionButtons_YesNo", Label = "")]
        [InlineData(Models.ConfirmButtonType.OkCancel, "Sure", "Cancel", TestDisplayName = "Confirmation_ButtonMode_RendersLocalizedLabelsAndCaptionButtons_OkCancel", Label = "")]
        public void Confirmation_ButtonMode_RendersLocalizedLabelsAndCaptionButtons(Models.ConfirmButtonType buttonMode, string acceptKey, string cancelKey)
        {
            var window = new Views.Confirm();
            try
            {
                window.SetData("Keep these changes?", buttonMode);
                ControlTestHost.Show(window);
                AssertRendered(window);

                var accept = window.FindControl<Button>("BtnYes");
                var cancel = window.FindControl<Button>("BtnNo");
                Assert.NotNull(accept);
                Assert.NotNull(cancel);
                Assert.Equal(LocalizedText(acceptKey), accept!.Content);
                Assert.Equal(LocalizedText(cancelKey), cancel!.Content);

                var captions = window.GetVisualDescendants().OfType<Views.CaptionButtons>().ToArray();
                Assert.Single(captions);
                Assert.True(captions[0].IsCloseButtonOnly);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTheory]
        [InlineData(false, TestDisplayName = "TextDiffView_Layout_RendersExactDocumentsAndVisualLines_Combined", Label = "")]
        [InlineData(true, TestDisplayName = "TextDiffView_Layout_RendersExactDocumentsAndVisualLines_Split", Label = "")]
        public void TextDiffView_Layout_RendersExactDocumentsAndVisualLines(bool split)
        {
            var view = new Views.TextDiffView { DataContext = CreateDiffContext(split) };
            var window = CreateWindow(view);
            try
            {
                ControlTestHost.Show(window);
                AssertRendered(window);

                var presenters = view.GetVisualDescendants().OfType<Views.ThemedTextDiffPresenter>().ToArray();
                Assert.Equal(split ? 2 : 1, presenters.Length);
                foreach (var presenter in presenters)
                {
                    Assert.True(presenter.TextArea.TextView.VisualLinesValid);
                    Assert.NotEmpty(presenter.TextArea.TextView.VisualLines);
                }

                var contextText = string.Concat(Enumerable.Range(3, 80).Select(line => $"// Context line {line}\n"));
                if (split)
                {
                    var sides = presenters.OfType<Views.SingleSideTextDiffPresenter>().ToArray();
                    Assert.Equal(2, sides.Length);
                    Assert.Single(sides, presenter => presenter.IsOld);
                    Assert.Equal("@@ -1,82 +1,82 @@\n// Example\nvar version = 11;\n" + contextText, sides.Single(presenter => presenter.IsOld).Text);
                    Assert.Equal("@@ -1,82 +1,82 @@\n// Example\nvar version = 12;\n" + contextText, sides.Single(presenter => !presenter.IsOld).Text);
                }
                else
                {
                    Assert.IsType<Views.CombinedTextDiffPresenter>(presenters[0]);
                    Assert.Equal("@@ -1,82 +1,82 @@\n// Example\nvar version = 11;\nvar version = 12;\n" + contextText, presenters[0].Text);
                }
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaFact]
        public void CombinedDiff_MouseWheel_UpdatesContextOffset()
        {
            var context = CreateDiffContext(false);
            var view = new Views.TextDiffView { DataContext = context };
            var window = CreateWindow(view);
            try
            {
                ControlTestHost.Show(window);
                AssertRendered(window);
                var presenter = view.GetVisualDescendants().OfType<Views.CombinedTextDiffPresenter>().Single();
                Assert.Equal(0, context.ScrollOffset.Y);
                Assert.Equal(0, presenter.VerticalOffset);

                ScrollWithWheel(window, presenter);

                Assert.True(context.ScrollOffset.Y > 0);
                Assert.Equal(context.ScrollOffset.Y, presenter.VerticalOffset, tolerance: 1);
            }
            finally
            {
                window.Close();
            }
        }

        [AvaloniaTheory]
        [InlineData(true, TestDisplayName = "SplitDiff_MouseWheelFromEitherSide_SynchronizesEditorsAndSharedOffset_Old", Label = "")]
        [InlineData(false, TestDisplayName = "SplitDiff_MouseWheelFromEitherSide_SynchronizesEditorsAndSharedOffset_New", Label = "")]
        public void SplitDiff_MouseWheelFromEitherSide_SynchronizesEditorsAndSharedOffset(bool scrollOldSide)
        {
            var context = CreateDiffContext(true);
            var view = new Views.TextDiffView { DataContext = context };
            var window = CreateWindow(view);
            try
            {
                ControlTestHost.Show(window);
                AssertRendered(window);
                var presenters = view.GetVisualDescendants().OfType<Views.SingleSideTextDiffPresenter>().ToArray();
                Assert.Equal(2, presenters.Length);
                Assert.Equal(0, context.ScrollOffset.Y);
                foreach (var presenter in presenters)
                    Assert.Equal(0, presenter.VerticalOffset);

                ScrollWithWheel(window, presenters.Single(presenter => presenter.IsOld == scrollOldSide));

                Assert.True(context.ScrollOffset.Y > 0);
                foreach (var presenter in presenters)
                    Assert.Equal(context.ScrollOffset.Y, presenter.VerticalOffset, tolerance: 1);

                context.ScrollOffset = new Vector(0, 240);
                AssertRendered(window);

                Assert.Equal(240, context.ScrollOffset.Y);
                foreach (var presenter in presenters)
                    Assert.Equal(240, presenter.VerticalOffset, tolerance: 1);
            }
            finally
            {
                window.Close();
            }
        }

        private static Window CreateWindow(Control content) => new() { Width = 1000, Height = 600, Content = content };

        private static string LocalizedText(string key)
        {
            var text = App.Text(key);
            Assert.NotEmpty(text);
            Assert.NotEqual($"Text.{key}", text);
            return text;
        }

        private static void AssertEmbeddedFont(App app, ThemeVariant theme, string resourceKey, string familyName)
        {
            Assert.True(app.TryGetResource(resourceKey, theme, out var resource));
            Assert.IsType<FontFamily>(resource);
            var glyphTypeface = new Typeface((FontFamily)resource!).GlyphTypeface;
            Assert.Equal(familyName, glyphTypeface.FamilyName);
            Assert.True(glyphTypeface.GlyphCount > 0);
            Assert.True(glyphTypeface.CharacterToGlyphMap.TryGetGlyph('A', out var glyph));
            Assert.True(glyph > 0);
        }

        private static ViewModels.TextDiffContext CreateDiffContext(bool split)
        {
            var option = new Models.DiffOption(new Models.Change { Path = "Example.cs" }, true);
            var diff = new Models.TextDiff
            {
                MaxLineNumber = 82,
                AddedLines = 1,
                DeletedLines = 1,
                Lines =
                [
                    new() { Type = Models.TextDiffLineType.Indicator, Content = "@@ -1,82 +1,82 @@" },
                    new() { Type = Models.TextDiffLineType.Normal, Content = "// Example", OldLineNumber = 1, NewLineNumber = 1 },
                    new() { Type = Models.TextDiffLineType.Deleted, Content = "var version = 11;", OldLineNumber = 2, Highlights = [new(14, 2)] },
                    new() { Type = Models.TextDiffLineType.Added, Content = "var version = 12;", NewLineNumber = 2, Highlights = [new(14, 2)] },
                ],
            };
            for (var line = 3; line <= 82; line++)
            {
                diff.Lines.Add(new Models.TextDiffLine
                {
                    Type = Models.TextDiffLineType.Normal,
                    Content = $"// Context line {line}",
                    OldLineNumber = line,
                    NewLineNumber = line,
                });
            }

            return split
                ? new ViewModels.TwoSideTextDiff(option, diff)
                : new ViewModels.CombinedTextDiff(option, diff);
        }

        private static void ScrollWithWheel(Window window, Views.ThemedTextDiffPresenter presenter)
        {
            var point = presenter.TextArea.TextView.TranslatePoint(new Point(40, 40), window);
            Assert.NotNull(point);
            window.MouseMove(point!.Value);
            window.MouseWheel(point.Value, new Vector(0, -5));
            AssertRendered(window);
        }

        private static void AssertRendered(Window window)
        {
            ControlTestHost.Layout(window);
            using var frame = window.CaptureRenderedFrame();
            Assert.NotNull(frame);
            Assert.True(frame!.PixelSize.Width > 0);
            Assert.True(frame.PixelSize.Height > 0);
        }
    }
}
