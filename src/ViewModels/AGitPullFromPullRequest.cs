using System.Threading;
using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    /// <summary>
    ///     Gets the new commits of a pull request into the current branch: `git pull remote refs/pull/N/head`.
    /// </summary>
    public class AGitPullFromPullRequest : Popup
    {
        public Models.Branch Current
        {
            get;
        }

        public Models.Remote Remote
        {
            get;
        }

        public Models.AGitProvider Provider
        {
            get;
        }

        public int Number
        {
            get;
        }

        public string DisplayNumber
        {
            get => Provider == Models.AGitProvider.GitLab ? $"!{Number}" : $"#{Number}";
        }

        public string Source
        {
            get => $"{Remote.Name} : {Models.AGit.GetPullRequestRef(Number, Provider)}";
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

        public bool UseRebase
        {
            get => _repo.UIStates.PreferRebaseInsteadOfMerge;
            set => _repo.UIStates.PreferRebaseInsteadOfMerge = value;
        }

        public AGitPullFromPullRequest(Repository repo, Models.Branch current, Models.Remote remote)
        {
            _repo = repo;
            Current = current;
            Remote = remote;
            Number = current.AGitLink.Number;
            Provider = current.AGitLink.Provider;
            CanTerminate = true;

            DealWithLocalChanges = Preferences.Instance.UseStashAndReapplyByDefault ?
                Models.DealWithLocalChanges.StashAndReapply :
                Models.DealWithLocalChanges.DoNothing;
        }

        public override async Task<bool> Sure()
        {
            using var lockWatcher = _repo.LockWatcher();
            var prRef = Models.AGit.GetPullRequestRef(Number, Provider);
            ProgressDescription = $"Pull {Remote.Name}/{prRef} ...";

            var log = _repo.CreateLog($"AGit: Pull from {(Provider == Models.AGitProvider.GitLab ? "Merge" : "Pull")} Request {DisplayNumber}");
            Use(log);

            _cancellation = new CancellationTokenSource();
            var token = _cancellation.Token;

            var changes = await new Commands.CountLocalChanges(_repo.FullPath, false).GetResultAsync();
            var needPopStash = false;
            if (changes > 0)
            {
                if (DealWithLocalChanges == Models.DealWithLocalChanges.StashAndReapply)
                {
                    var succ = await new Commands.Stash(_repo.FullPath).Use(log).PushAsync("PULL_AUTO_STASH", false);
                    if (!succ)
                    {
                        log.Complete();
                        _repo.MarkWorkingCopyDirtyManually();
                        _cancellation = null;
                        return false;
                    }

                    needPopStash = true;
                }
                else if (DealWithLocalChanges == Models.DealWithLocalChanges.Discard)
                {
                    await Commands.Discard.AllAsync(_repo.FullPath, true, false, false, log);
                }
            }

            var rs = false;
            if (!token.IsCancellationRequested)
            {
                // `git pull` fetches the given ref and merges (or rebases onto) it, the same as with an upstream branch.
                var pullRequestHead = new Models.Branch() { Name = Models.AGit.GetPullRequestRef(Number, Provider) };
                rs = await new Commands.Pull(_repo.FullPath, Remote, pullRequestHead, UseRebase)
                    .WithCancellation(token)
                    .Use(log)
                    .ExecAsync();

                if (rs)
                {
                    await _repo.AutoUpdateSubmodulesAsync(log);

                    if (needPopStash)
                        await new Commands.Stash(_repo.FullPath).Use(log).PopAsync("stash@{0}");
                }
            }

            log.Complete();

            if (_repo.SelectedViewIndex == 0)
            {
                var head = await new Commands.QueryRevisionByRefName(_repo.FullPath, "HEAD").GetResultAsync();
                _repo.NavigateToCommit(head, true);
            }

            _cancellation = null;
            return rs;
        }

        public override void Terminate()
        {
            // Just fire cancel event and UI will auto wait the `Sure` complete
            var _ = _cancellation?.CancelAsync();
        }

        private readonly Repository _repo = null;
        private CancellationTokenSource _cancellation = null;
    }
}
