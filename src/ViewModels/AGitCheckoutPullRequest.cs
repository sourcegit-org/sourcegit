using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    /// <summary>
    ///     Checks out a pull request, given its number, into a new local branch, the way the Forgejo AGit documentation describes it:
    ///     `git fetch remote refs/pull/N/head:local`, `git checkout local`, then makes `local` track `refs/pull/N/head`.
    /// </summary>
    public class AGitCheckoutPullRequest : Popup
    {
        public int Provider
        {
            get => (int)_provider;
            set
            {
                if (SetProperty(ref _provider, (Models.AGitProvider)value))
                {
                    OnPropertyChanged(nameof(IsForgejoGitea));
                    OnPropertyChanged(nameof(IsGitLab));
                    OnPropertyChanged(nameof(NumberPlaceholder));
                    OnPropertyChanged(nameof(TrackLabel));
                    OnPropertyChanged(nameof(TrackToolTip));
                    UpdateLocalBranchName();
                }
            }
        }

        public bool IsForgejoGitea
        {
            get => _provider == Models.AGitProvider.ForgejoGitea;
        }

        public bool IsGitLab
        {
            get => _provider == Models.AGitProvider.GitLab;
        }

        public string NumberPlaceholder
        {
            get => App.Text(IsGitLab ? "AGit.GitLab.CheckoutMergeRequest.Placeholder" : "AGit.CheckoutPullRequest.PullRequest.Placeholder");
        }

        public string TrackLabel
        {
            get => App.Text(IsGitLab ? "AGit.GitLab.CheckoutMergeRequest.Track" : "AGit.CheckoutPullRequest.Track");
        }

        public string TrackToolTip
        {
            get => IsGitLab
                ? "branch.<name>.merge = refs/merge-requests/<N>/head"
                : "branch.<name>.merge = refs/pull/<N>/head";
        }

        public List<Models.Remote> Remotes
        {
            get => _repo.Remotes;
        }

        [Required(ErrorMessage = "Remote is required!!!")]
        public Models.Remote SelectedRemote
        {
            get => _selectedRemote;
            set
            {
                if (SetProperty(ref _selectedRemote, value, true))
                {
                    Provider = (int)Models.AGit.DetectProvider(_selectedRemote);
                }
            }
        }

        [Required(ErrorMessage = "Pull request number is required!")]
        [CustomValidation(typeof(AGitCheckoutPullRequest), nameof(ValidateNumber))]
        public string Number
        {
            get => _number;
            set
            {
                if (SetProperty(ref _number, value, true))
                    UpdateLocalBranchName();
            }
        }

        [Required(ErrorMessage = "Branch name is required!")]
        [CustomValidation(typeof(AGitCheckoutPullRequest), nameof(ValidateBranchName))]
        public string LocalBranchName
        {
            get => _localBranchName;
            set => SetProperty(ref _localBranchName, value, true);
        }

        public bool HasLocalChanges
        {
            get => _repo.LocalChangesCount > 0;
        }

        public Models.DealWithLocalChanges DealWithLocalChanges
        {
            get;
            set;
        }

        public bool CheckoutAfterFetch
        {
            get => _checkoutAfterFetch;
            set => SetProperty(ref _checkoutAfterFetch, value);
        }

        public bool Track
        {
            get;
            set;
        } = true;

        public AGitCheckoutPullRequest(Repository repo, Models.AGitProvider? initialProvider = null)
        {
            _repo = repo;

            DealWithLocalChanges = Preferences.Instance.UseStashAndReapplyByDefault ?
                Models.DealWithLocalChanges.StashAndReapply :
                Models.DealWithLocalChanges.DoNothing;

            _selectedRemote = _repo.Remotes.Find(x => x.Name.Equals(_repo.Settings.DefaultRemote, StringComparison.Ordinal));
            if (_selectedRemote == null && _repo.Remotes.Count > 0)
                _selectedRemote = _repo.Remotes[0];

            _provider = initialProvider ?? Models.AGit.DetectProvider(_selectedRemote);
        }

        public static ValidationResult ValidateNumber(string number, ValidationContext ctx)
        {
            if (!TryParseNumber(number, out _))
                return new ValidationResult("Bad pull request number! It must be a number greater than 0, like 3 or #3.");

            return ValidationResult.Success;
        }

        public static ValidationResult ValidateBranchName(string name, ValidationContext ctx)
        {
            if (ctx.ObjectInstance is not AGitCheckoutPullRequest checkout)
                return new ValidationResult("Missing runtime context to validate branch name!");

            if (!Models.RefName.IsValidBranchName(name))
                return new ValidationResult("Bad branch name format!");

            foreach (var b in checkout._repo.Branches)
            {
                if (b.IsLocal && b.Name.Equals(name, StringComparison.Ordinal))
                    return new ValidationResult("A branch with same name already exists!");
            }

            return ValidationResult.Success;
        }

        public override async Task<bool> Sure()
        {
            using var lockWatcher = _repo.LockWatcher();

            TryParseNumber(_number, out var number);
            var name = _localBranchName;
            ProgressDescription = $"Fetch pull request #{number} into '{name}' ...";

            var log = _repo.CreateLog($"AGit: Checkout Pull Request #{number}");
            Use(log);

            if (_checkoutAfterFetch && _repo.CurrentBranch is { IsDetachedHead: true })
            {
                var refs = await new Commands.QueryRefsContainsCommit(_repo.FullPath, _repo.CurrentBranch.Head).GetResultAsync();
                if (refs.Count == 0)
                {
                    var msg = App.Text("Checkout.WarnLostCommits");
                    var shouldContinue = await App.AskConfirmAsync(msg);
                    if (!shouldContinue)
                    {
                        log.Complete();
                        return true;
                    }
                }
            }

            // Fails with "couldn't find remote ref" when the remote has no such pull/merge request.
            var succ = await new Commands.AGit(_repo.FullPath, _selectedRemote).Use(log).FetchPullRequestAsync(number, name, _provider);
            if (!succ)
            {
                log.Complete();
                return false;
            }

            if (Track)
                await new Commands.AGit(_repo.FullPath, _selectedRemote).Use(log).LinkAsync(name, number, _provider);

            if (_checkoutAfterFetch)
            {
                ProgressDescription = $"Checkout '{name}' ...";

                var needPopStash = false;
                if (DealWithLocalChanges == Models.DealWithLocalChanges.StashAndReapply)
                {
                    var changes = await new Commands.CountLocalChanges(_repo.FullPath, false).GetResultAsync();
                    if (changes > 0)
                    {
                        succ = await new Commands.Stash(_repo.FullPath)
                            .Use(log)
                            .PushAsync("CHECKOUT_PULL_REQUEST_AUTO_STASH", false);

                        if (!succ)
                        {
                            log.Complete();
                            _repo.MarkBranchesDirtyManually();
                            return false;
                        }

                        needPopStash = true;
                    }
                }

                var force = DealWithLocalChanges == Models.DealWithLocalChanges.Discard;
                succ = await new Commands.Checkout(_repo.FullPath)
                    .Use(log)
                    .BranchAsync(name, force);

                if (succ)
                {
                    await _repo.AutoUpdateSubmodulesAsync(log);

                    if (needPopStash)
                        await new Commands.Stash(_repo.FullPath)
                            .Use(log)
                            .PopAsync("stash@{0}");
                }
            }

            log.Complete();
            _repo.MarkBranchesDirtyManually();
            return succ;
        }

        // Pull/merge requests are often written `#3` or `!3`.
        private static bool TryParseNumber(string text, out int number)
        {
            number = 0;
            return !string.IsNullOrWhiteSpace(text) && int.TryParse(text.Trim().TrimStart('#', '!'), out number) && number > 0;
        }

        // shortcut: the name follows the number and remote, so a name typed before them is replaced; keep typed names if users ask.
        private void UpdateLocalBranchName()
        {
            if (_selectedRemote == null || !TryParseNumber(_number, out var number))
                return;

            var prefix = _provider == Models.AGitProvider.GitLab ? "mr" : "pr";
            var name = $"{prefix}/{number}";
            if (_repo.Branches.Find(x => x.IsLocal && x.Name.Equals(name, StringComparison.Ordinal)) != null)
                name = $"{prefix}/{_selectedRemote.Name}/{number}";

            LocalBranchName = name;
        }

        private readonly Repository _repo = null;
        private Models.AGitProvider _provider = Models.AGitProvider.ForgejoGitea;
        private Models.Remote _selectedRemote = null;
        private string _number = string.Empty;
        private string _localBranchName = string.Empty;
        private bool _checkoutAfterFetch = true;
    }
}
