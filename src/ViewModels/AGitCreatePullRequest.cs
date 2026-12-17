using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    /// <summary>
    ///     Creates or updates a pull request with the AGit-flow push interface:
    ///     `git push <remote> <local>:refs/for/<target>/<topic> -o title=... -o description=... -o force-push=true`.
    ///     Pushing again with the same topic updates the pull request created before.
    /// </summary>
    public class AGitCreatePullRequest : Popup
    {
        public bool HasSpecifiedLocalBranch
        {
            get;
        }

        public List<Models.Branch> LocalBranches
        {
            get;
        }

        [Required(ErrorMessage = "Local branch is required!!!")]
        public Models.Branch SelectedLocalBranch
        {
            get => _selectedLocalBranch;
            set
            {
                if (SetProperty(ref _selectedLocalBranch, value, true))
                    PostLocalBranchChanged();
            }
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
                    if (!_isInitializing)
                        _providerManuallySelected = false;
                    PostRemoteChanged();
                }
            }
        }

        public List<Models.Branch> TargetBranches
        {
            get => _targetBranches;
            private set => SetProperty(ref _targetBranches, value);
        }

        [Required(ErrorMessage = "Target branch is required!!!")]
        public Models.Branch SelectedTargetBranch
        {
            get => _selectedTargetBranch;
            set
            {
                if (SetProperty(ref _selectedTargetBranch, value, true) && !string.IsNullOrEmpty(_topic))
                    ValidateProperty(_topic, nameof(Topic));
            }
        }

        public int Provider
        {
            get => (int)_provider;
            set => SetProvider((Models.AGitProvider)value, !_isInitializing);
        }

        public bool IsForgejoGitea
        {
            get => _provider == Models.AGitProvider.ForgejoGitea;
        }

        public bool IsGitLab
        {
            get => _provider == Models.AGitProvider.GitLab;
        }

        public string TopicPlaceholder
        {
            get => App.Text(IsGitLab ? "AGit.GitLab.RemoteBranch.Placeholder" : "AGit.CreatePullRequest.Topic.Placeholder");
        }

        public string TopicTip
        {
            get => App.Text(IsGitLab ? "AGit.GitLab.RemoteBranch.Tip" : "AGit.CreatePullRequest.Topic.Tip");
        }

        public int RefType
        {
            get => (int)_refType;
            set
            {
                if (SetProperty(ref _refType, (Models.AGitRefType)value))
                {
                    OnPropertyChanged(nameof(IsRefTypeIgnored));
                    OnPropertyChanged(nameof(IsTrackVisible));
                }
            }
        }

        public bool IsRefTypeIgnored
        {
            get => IsForgejoGitea && _refType != Models.AGitRefType.For;
        }

        [Required(ErrorMessage = "Topic is required!!!")]
        [CustomValidation(typeof(AGitCreatePullRequest), nameof(ValidateTopic))]
        public string Topic
        {
            get => _topic;
            set => SetProperty(ref _topic, value, true);
        }

        public bool TopicAsPushOption
        {
            get;
            set;
        } = true;

        public string Title
        {
            get;
            set;
        } = string.Empty;

        public string Description
        {
            get;
            set;
        } = string.Empty;

        public bool ForcePush
        {
            get;
            set;
        }

        public bool Draft
        {
            get => _draft;
            set
            {
                if (SetProperty(ref _draft, value) && value)
                    AutoMerge = false;
            }
        }

        public bool RemoveSourceBranch
        {
            get;
            set;
        }

        public bool AutoMerge
        {
            get => _autoMerge;
            set => SetProperty(ref _autoMerge, value);
        }

        public bool IsTrackUpstreamVisible
        {
            get => _selectedLocalBranch is { IsDetachedHead: false } && IsGitLab;
        }

        public bool TrackUpstream
        {
            get => _trackUpstream;
            set => SetProperty(ref _trackUpstream, value);
        }

        public bool IsTrackVisible
        {
            get => _selectedLocalBranch is { IsDetachedHead: false } && IsForgejoGitea && _refType == Models.AGitRefType.For;
        }

        public bool Track
        {
            get => _track;
            set => SetProperty(ref _track, value);
        }

        public AGitCreatePullRequest(Repository repo, Models.Branch localBranch, Models.AGitProvider? initialProvider = null)
        {
            _repo = repo;
            _initialProvider = initialProvider;

            LocalBranches = new List<Models.Branch>();
            Models.Branch current = null;
            foreach (var branch in _repo.Branches)
            {
                if (!branch.IsLocal)
                    continue;

                LocalBranches.Add(branch);
                if (branch.IsCurrent)
                    current = branch;
            }

            if (localBranch != null)
            {
                if (!LocalBranches.Contains(localBranch))
                    LocalBranches.Add(localBranch);

                HasSpecifiedLocalBranch = true;
                SelectedLocalBranch = localBranch;
            }
            else
            {
                HasSpecifiedLocalBranch = false;
                SelectedLocalBranch = current;
            }

            _isInitializing = false;
        }

        public static ValidationResult ValidateTopic(string topic, ValidationContext ctx)
        {
            // The topic becomes the head branch of the pull request on the server: `<user>/<topic>`.
            if (!Models.RefName.IsValidBranchName(topic))
                return new ValidationResult("Bad topic format! It must be a valid branch name.");

            if (ctx.ObjectInstance is AGitCreatePullRequest vm &&
                vm.IsGitLab &&
                vm.SelectedTargetBranch != null &&
                vm.SelectedTargetBranch.Name.Equals(topic, StringComparison.Ordinal))
            {
                return new ValidationResult("Remote branch must differ from target branch to create a merge request!");
            }

            return ValidationResult.Success;
        }

        public override bool CanStartDirectly()
        {
            // Title, description and topic usually need to be reviewed before creating a pull request.
            return false;
        }

        public override async Task<bool> Sure()
        {
            using var lockWatcher = _repo.LockWatcher();

            var local = _selectedLocalBranch;
            var localRef = local.IsDetachedHead ? "HEAD" : $"refs/heads/{local.Name}";

            if (IsGitLab)
            {
                ProgressDescription = $"Push {(local.IsDetachedHead ? "HEAD" : local.Name)} -> {_selectedRemote.Name}/{_topic} (MR -> {_selectedTargetBranch.Name}) ...";

                var glLog = _repo.CreateLog("GitLab: Create Merge Request");
                Use(glLog);

                var mrNumber = await new Commands.AGit(_repo.FullPath, _selectedRemote)
                    .Use(glLog)
                    .PushGitLabMergeRequestAsync(
                        localRef,
                        _topic,
                        _selectedTargetBranch.Name,
                        Title,
                        Description,
                        Draft,
                        RemoveSourceBranch,
                        AutoMerge,
                        ForcePush,
                        IsTrackUpstreamVisible && _trackUpstream);

                glLog.Complete();
                if (mrNumber < 0)
                    return false;

                _repo.MarkBranchesDirtyManually();
                if (mrNumber > 0)
                    _repo.SendNotification(App.Text("AGit.GitLab.CreatedMergeRequest", mrNumber, _selectedRemote.Name));
                else
                    _repo.SendNotification(App.Text("AGit.GitLab.PushedMergeRequest", _selectedRemote.Name));

                return true;
            }

            var target = $"{Models.AGit.GetRefPrefix(_refType)}{_selectedTargetBranch.Name}";
            ProgressDescription = $"Push {(local.IsDetachedHead ? "HEAD" : local.Name)} -> {target} ({_topic}) ...";

            var log = _repo.CreateLog("AGit: Create Pull Request");
            Use(log);

            var number = await new Commands.AGit(_repo.FullPath, _selectedRemote)
                .Use(log)
                .PushForReviewAsync(localRef, _refType, _selectedTargetBranch.Name, _topic, TopicAsPushOption, Title, Description, ForcePush);

            if (number < 0)
            {
                log.Complete();
                return false;
            }

            if (_refType == Models.AGitRefType.For && IsTrackVisible && _track)
            {
                // Older Git clients don't print the ref that the server reports back. Find the pull request by its head.
                if (number == 0)
                {
                    var head = await new Commands.QueryRevisionByRefName(_repo.FullPath, localRef).GetResultAsync();
                    var (pullRequests, _) = await new Commands.AGit(_repo.FullPath, _selectedRemote).QueryPullRequestsAsync();
                    var found = pullRequests.Find(x => x.Head.Equals(head, StringComparison.OrdinalIgnoreCase));
                    if (found != null)
                        number = found.Number;
                }

                if (number > 0)
                {
                    await new Commands.AGit(_repo.FullPath, _selectedRemote).Use(log).LinkAsync(local.Name, number);
                    _repo.MarkBranchesDirtyManually();
                }
                else
                {
                    log.AppendLine("Can NOT find the pull request created by this push. The local branch is not linked to it.");
                }
            }

            log.Complete();

            if (number > 0)
                _repo.SendNotification(App.Text("AGit.PushedToPullRequest", number, _selectedRemote.Name));

            return true;
        }

        private void PostLocalBranchChanged()
        {
            if (_selectedLocalBranch == null)
                return;

            OnPropertyChanged(nameof(IsTrackVisible));
            OnPropertyChanged(nameof(IsTrackUpstreamVisible));

            // Track the pull request by default, except when this would replace an existing upstream.
            Track = _selectedLocalBranch.AGitLink == null && string.IsNullOrEmpty(_selectedLocalBranch.Upstream);
            TrackUpstream = string.IsNullOrEmpty(_selectedLocalBranch.Upstream);

            // There's no good default topic for a detached HEAD. Keep what was typed before.
            if (!_selectedLocalBranch.IsDetachedHead)
                Topic = _selectedLocalBranch.Name;

            // Prefer the remote of the pull request (if any), then the remote of upstream, then the default remote.
            Models.Remote remote = null;
            if (_selectedLocalBranch.AGitLink != null)
                remote = _repo.Remotes.Find(x => x.Name.Equals(_selectedLocalBranch.AGitLink.Remote, StringComparison.Ordinal));

            if (remote == null && !string.IsNullOrEmpty(_selectedLocalBranch.Upstream))
            {
                var upstream = _repo.Branches.Find(x => !x.IsLocal && x.FullName.Equals(_selectedLocalBranch.Upstream, StringComparison.Ordinal));
                if (upstream != null)
                    remote = _repo.Remotes.Find(x => x.Name.Equals(upstream.Remote, StringComparison.Ordinal));
            }

            if (remote == null && !string.IsNullOrEmpty(_repo.Settings.DefaultRemote))
                remote = _repo.Remotes.Find(x => x.Name.Equals(_repo.Settings.DefaultRemote, StringComparison.Ordinal));

            if (remote == null && _repo.Remotes.Count > 0)
                remote = _repo.Remotes[0];

            if (remote == _selectedRemote)
                PostRemoteChanged();
            else
                SelectedRemote = remote;
        }

        private void PostRemoteChanged()
        {
            if (_selectedRemote == null)
                return;

            var branches = new List<Models.Branch>();
            foreach (var branch in _repo.Branches)
            {
                if (!branch.IsLocal && _selectedRemote.Name.Equals(branch.Remote, StringComparison.Ordinal))
                    branches.Add(branch);
            }

            // Keep the selected target if the new remote has it, otherwise guess the default branch of the remote.
            Models.Branch selected = null;
            if (_selectedTargetBranch != null)
                selected = branches.Find(x => x.Name.Equals(_selectedTargetBranch.Name, StringComparison.Ordinal));

            foreach (var name in DEFAULT_TARGETS)
            {
                if (selected != null)
                    break;

                selected = branches.Find(x => x.Name.Equals(name, StringComparison.Ordinal));
            }

            if (selected == null && branches.Count > 0)
                selected = branches[0];

            TargetBranches = branches;
            SelectedTargetBranch = selected;
            if (!_providerManuallySelected)
                SetProvider(_initialProvider ?? Models.AGit.DetectProvider(_selectedRemote), false);
            _initialProvider = null;
        }

        private void SetProvider(Models.AGitProvider provider, bool manual)
        {
            if (manual)
                _providerManuallySelected = true;

            if (SetProperty(ref _provider, provider, false, nameof(Provider)))
            {
                OnPropertyChanged(nameof(IsForgejoGitea));
                OnPropertyChanged(nameof(IsGitLab));
                OnPropertyChanged(nameof(IsRefTypeIgnored));
                OnPropertyChanged(nameof(IsTrackVisible));
                OnPropertyChanged(nameof(IsTrackUpstreamVisible));
                OnPropertyChanged(nameof(TopicPlaceholder));
                OnPropertyChanged(nameof(TopicTip));

                if (!string.IsNullOrEmpty(_topic))
                    ValidateProperty(_topic, nameof(Topic));
            }
        }

        private static readonly string[] DEFAULT_TARGETS = ["main", "master", "develop", "dev"];

        private readonly Repository _repo = null;
        private bool _isInitializing = true;
        private bool _providerManuallySelected = false;
        private Models.AGitProvider? _initialProvider = null;
        private Models.Branch _selectedLocalBranch = null;
        private Models.Remote _selectedRemote = null;
        private List<Models.Branch> _targetBranches = [];
        private Models.Branch _selectedTargetBranch = null;
        private Models.AGitProvider _provider = Models.AGitProvider.ForgejoGitea;
        private Models.AGitRefType _refType = Models.AGitRefType.For;
        private string _topic = null;
        private bool _draft = false;
        private bool _autoMerge = false;
        private bool _track = false;
        private bool _trackUpstream = false;
    }
}
