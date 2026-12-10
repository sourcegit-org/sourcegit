using Avalonia.Headless.XUnit;

using Xunit;

namespace SourceGit.Tests
{
    public class WorkflowTests
    {
        [Fact]
        [Trait("Category", "Unit")]
        public void ConventionalCommit_RejectsMissingFieldsAndRecoversWithoutApplying()
        {
            var applied = new List<string>();
            var builder = new ViewModels.ConventionalCommitMessageBuilder(string.Empty, applied.Add);

            Assert.False(builder.Apply());
            Assert.NotEmpty(builder.GetErrors(nameof(builder.Description)));
            Assert.Empty(applied);
            builder.Description = "summary";
            builder.SelectedType = null;
            Assert.False(builder.Apply());
            Assert.NotEmpty(builder.GetErrors(nameof(builder.SelectedType)));
            Assert.Empty(applied);

            builder.SelectedType = builder.Types.Single(x => x.Type == "feat");
            Assert.True(builder.Apply());
            Assert.False(builder.HasErrors);
            Assert.Equal(new[] { $"feat: summary{Environment.NewLine}{Environment.NewLine}" }, applied);
        }

        [Fact]
        [Trait("Category", "Unit")]
        public void ConventionalCommit_ComposesScopeDetailsBreakingChangeAndClosedIssue()
        {
            string? applied = null;
            var builder = new ViewModels.ConventionalCommitMessageBuilder(string.Empty, message => applied = message)
            {
                Scope = "api",
                Description = "replace the old endpoint",
                Detail = "Clients can migrate using the new route.",
                BreakingChanges = "the legacy route was removed",
                ClosedIssue = "#42",
            };
            builder.SelectedType = builder.Types.Single(x => x.Type == "fix");

            Assert.True(builder.Apply());

            var nl = Environment.NewLine;
            Assert.Equal($"fix(api)!: replace the old endpoint{nl}{nl}Clients can migrate using the new route.{nl}{nl}BREAKING CHANGE: the legacy route was removed{nl}{nl}Closed #42", applied);
        }

        [Fact]
        [Trait("Category", "Unit")]
        public void ConventionalCommit_SelectedTypePrefillsOnlyWhenConfigured()
        {
            var builder = new ViewModels.ConventionalCommitMessageBuilder(string.Empty, _ => { }) { Description = "written by user" };

            builder.SelectedType = new Models.ConventionalCommitType("Documentation", "docs", "") { PrefillShortDesc = "document the API" };
            Assert.Equal("document the API", builder.Description);
            builder.Description = "custom summary";
            builder.SelectedType = new Models.ConventionalCommitType("Tests", "test", "");
            Assert.Equal("custom summary", builder.Description);
        }

        [Fact]
        [Trait("Category", "Unit")]
        public void AddRemote_ValidatesDuplicateNameUrlAndSSHKeyConditionally()
        {
            using var directory = new TestDirectory();
            var repo = CreateRepository(directory);
            repo.Remotes.Add(new Models.Remote { Name = "origin", URL = "https://example.test/repo.git" });
            var form = new ViewModels.AddRemote(repo) { Name = "origin", Url = "https://example.test/other.git" };

            Assert.False(form.Check());
            Assert.NotEmpty(form.GetErrors(nameof(form.Name)));
            form.Name = "backup";
            form.Url = "https://example.test/repo.git";
            Assert.False(form.Check());
            Assert.NotEmpty(form.GetErrors(nameof(form.Url)));
            form.Url = "https://example.test/backup.git";
            form.SSHKey = System.IO.Path.Combine(directory.Path, "missing-key");
            Assert.False(form.UseSSH);
            Assert.True(form.Check());

            form.Url = "git@example.test:org/backup.git";
            Assert.True(form.UseSSH);
            Assert.False(form.Check());
            Assert.NotEmpty(form.GetErrors(nameof(form.SSHKey)));
            form.SSHKey = string.Empty;
            Assert.True(form.Check());
            form.SSHKey = directory.WriteFile("test-key", "test fixture key contents");
            Assert.True(form.Check());
            form.SSHKey = System.IO.Path.Combine(directory.Path, "missing-key");
            Assert.True(form.HasErrors);
            form.Url = "https://example.test/backup.git";
            Assert.True(form.Check());
            Assert.Empty(form.GetErrors(nameof(form.SSHKey)));
        }

        [Fact]
        [Trait("Category", "Unit")]
        public async Task SetPushUrl_EmptyInputCanRemoveOverrideAndUnchangedInputCompletesLocally()
        {
            var remote = new Models.Remote { Name = "origin", URL = "https://example.test/fetch.git", PushURL = "https://example.test/push.git" };
            var form = new ViewModels.SetPushURL(null, remote);

            Assert.Equal("https://example.test/push.git", form.PushURL);
            Assert.True(await form.Sure(), "An unchanged URL must return before accessing a repository or Git.");
            Assert.Equal("https://example.test/push.git", remote.PushURL);
            form.PushURL = "not a remote URL";
            Assert.False(form.Check());
            form.PushURL = string.Empty;
            Assert.True(form.Check());
            Assert.False(form.HasErrors);
            var fallback = new ViewModels.SetPushURL(null, new Models.Remote { Name = "origin", URL = "https://example.test/fetch.git", PushURL = string.Empty });
            Assert.Equal("https://example.test/fetch.git", fallback.PushURL);
        }

        [AvaloniaFact]
        [Trait("Category", "Headless")]
        public void CustomActionPalette_FiltersScopeSortsGlobalsFirstAndKeepsVisibleSelection()
        {
            using var state = new TestPreferencesScope();
            using var directory = new TestDirectory();
            var palette = CreateActionPalette(state, directory);
            Assert.Equal(new[]
            {
                ("global alpha", true), ("Global beta", true), ("local alpha", false), ("Local beta", false),
            }, palette.VisibleActions.Select(x => (x.Name, x.IsGlobal)));
            var local = palette.VisibleActions[2];
            palette.Selected = local;

            palette.Filter = "  ALPHA  ";

            Assert.Equal(new[] { "global alpha", "local alpha" }, palette.VisibleActions.Select(x => x.Name));
            Assert.Same(local, palette.Selected);
            palette.Filter = "global";
            Assert.Equal(new[] { "global alpha", "Global beta" }, palette.VisibleActions.Select(x => x.Name));
            Assert.Equal("global alpha", palette.Selected.Name);
        }

        [AvaloniaFact]
        [Trait("Category", "Headless")]
        public void CustomActionPalette_NoMatchesClearSelectionAndClearFilterRestoresOptions()
        {
            using var state = new TestPreferencesScope();
            using var directory = new TestDirectory();
            var palette = CreateActionPalette(state, directory);

            palette.Filter = "no action matches this";
            Assert.Empty(palette.VisibleActions);
            Assert.Null(palette.Selected);
            palette.ClearFilter();
            Assert.Empty(palette.Filter);
            Assert.Equal(new[] { "global alpha", "Global beta", "local alpha", "Local beta" }, palette.VisibleActions.Select(x => x.Name));
        }

        [Fact]
        [Trait("Category", "Unit")]
        public void LauncherPage_DirtyFlagsCanBeAddedAndRemovedIndependently()
        {
            var page = new ViewModels.LauncherPage(new ViewModels.RepositoryNode(), null);
            page.ChangeDirtyState(Models.DirtyState.HasLocalChanges, false);
            page.ChangeDirtyState(Models.DirtyState.HasPendingPullOrPush, false);
            page.ChangeDirtyState(Models.DirtyState.HasLocalChanges, false);
            Assert.Equal(Models.DirtyState.HasLocalChanges | Models.DirtyState.HasPendingPullOrPush, page.DirtyState);
            page.ChangeDirtyState(Models.DirtyState.HasLocalChanges, true);
            page.ChangeDirtyState(Models.DirtyState.HasLocalChanges, true);
            Assert.Equal(Models.DirtyState.HasPendingPullOrPush, page.DirtyState);
            page.ChangeDirtyState(Models.DirtyState.HasPendingPullOrPush, true);
            Assert.Equal(Models.DirtyState.None, page.DirtyState);
        }

        [Fact]
        [Trait("Category", "Unit")]
        public void LauncherPage_CancelPreservesRunningPopupButClearsIdlePopup()
        {
            var popup = new ViewModels.Popup { InProgress = true };
            var page = new ViewModels.LauncherPage(new ViewModels.RepositoryNode(), null) { Popup = popup };

            page.CancelPopup();
            Assert.Same(popup, page.Popup);
            Assert.False(page.CanCreatePopup());
            popup.InProgress = false;
            page.CancelPopup();
            Assert.Null(page.Popup);
            Assert.True(page.CanCreatePopup());
        }

        [Fact]
        [Trait("Category", "Unit")]
        public async Task LauncherPage_ProcessInvalidPopupDoesNotBeginWork()
        {
            var popup = new ViewModels.CreateGroup(null);
            var page = new ViewModels.LauncherPage(new ViewModels.RepositoryNode(), null) { Popup = popup };

            await page.ProcessPopupAsync();

            Assert.Same(popup, page.Popup);
            Assert.False(popup.InProgress);
            Assert.True(popup.HasErrors);
            Assert.NotEmpty(popup.GetErrors(nameof(popup.Name)));
        }

        [Theory]
        [InlineData(true)]
        [InlineData(false)]
        [Trait("Category", "Unit")]
        public async Task LauncherPage_PopupCompletionClearsOnlySuccessfulWorkAndPreventsReentry(bool succeeds)
        {
            var popup = new ControlledPopup();
            var page = new ViewModels.LauncherPage(new ViewModels.RepositoryNode(), null) { Popup = popup };

            var running = page.ProcessPopupAsync();
            Assert.True(popup.InProgress);
            Assert.False(page.CanCreatePopup());
            await page.ProcessPopupAsync();
            page.CancelPopup();
            Assert.Same(popup, page.Popup);
            Assert.Equal(1, popup.Starts);
            popup.Completion.SetResult(succeeds);
            await running;

            Assert.False(popup.InProgress);
            Assert.True(page.CanCreatePopup());
            Assert.Same(succeeds ? null : popup, page.Popup);
        }

        private static ViewModels.Repository CreateRepository(TestDirectory directory) =>
            new(false, directory.Path, directory.CreateDirectory(".git"));

        private static ViewModels.ExecuteCustomActionCommandPalette CreateActionPalette(TestPreferencesScope state, TestDirectory directory)
        {
            state.Preferences.CustomActions =
            [
                new Models.CustomAction { Name = "Global beta", Scope = Models.CustomActionScope.Repository },
                new Models.CustomAction { Name = "ignored global", Scope = Models.CustomActionScope.Commit },
                new Models.CustomAction { Name = "global alpha", Scope = Models.CustomActionScope.Repository },
            ];
            directory.WriteFile(".git/sourcegit.settings", """
                {"CustomActions":[{"Name":"Local beta","Scope":0},{"Name":"ignored local","Scope":1},{"Name":"local alpha","Scope":0}]}
                """);
            return new ViewModels.ExecuteCustomActionCommandPalette(CreateRepository(directory));
        }

        internal sealed class ControlledPopup : ViewModels.Popup
        {
            public TaskCompletionSource<bool> Completion { get; } = new(TaskCreationOptions.RunContinuationsAsynchronously);
            public int Starts { get; private set; }

            public override Task<bool> Sure()
            {
                Starts++;
                return Completion.Task;
            }
        }
    }
}
