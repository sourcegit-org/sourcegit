using System.Threading;
using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    /// <summary>
    ///     Updates a pull request with a local branch that tracks it: `git push [--force] remote refs/heads/local:refs/pull/N/head`.
    /// </summary>
    public class AGitPushToPullRequest : Popup
    {
        public Models.Branch LocalBranch
        {
            get;
        }

        public Models.Remote Remote
        {
            get;
        }

        public int Number
        {
            get;
        }

        public string Target
        {
            get => $"{Remote.Name} : {Models.AGit.GetPullRequestRef(Number)}";
        }

        public bool Force
        {
            get;
            set;
        }

        public AGitPushToPullRequest(Repository repo, Models.Branch localBranch, Models.Remote remote)
        {
            _repo = repo;
            LocalBranch = localBranch;
            Remote = remote;
            Number = localBranch.AGitLink.Number;
            CanTerminate = true;
        }

        public override async Task<bool> Sure()
        {
            using var lockWatcher = _repo.LockWatcher();
            ProgressDescription = $"Push {LocalBranch.Name} -> {Remote.Name}/{Models.AGit.GetPullRequestRef(Number)} ...";

            var log = _repo.CreateLog($"AGit: Push to Pull Request #{Number}");
            Use(log);

            _cancellation = new CancellationTokenSource();
            var succ = await new Commands.AGit(_repo.FullPath, Remote)
                .WithCancellation(_cancellation.Token)
                .Use(log)
                .PushToPullRequestAsync(LocalBranch.Name, Number, Force);

            log.Complete();
            _cancellation = null;
            return succ;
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
