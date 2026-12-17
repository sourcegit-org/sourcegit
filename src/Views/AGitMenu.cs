using System.Collections.Generic;

using Avalonia.Controls;

namespace SourceGit.Views
{
    /// <summary>
    ///     Menu items of the AGit-flow workflow (Forgejo, Gitea), shared by the repository toolbar and the branch tree.
    /// </summary>
    public static class AGitMenu
    {
        /// <summary>
        ///     Submenu of a local branch: create a pull request from it and, if it tracks one, push to it, pull from it, etc.
        /// </summary>
        public static MenuItem CreateSubmenuForLocalBranch(Control host, ViewModels.Repository repo, Models.Branch branch)
        {
            var create = new MenuItem();
            create.Header = App.Text(repo.HasGitLabRemote() && !repo.IsAGitFlowEnabled() ? "AGit.GitLab.CreateMergeRequest" : "AGit.CreatePullRequest");
            create.Icon = host.CreateMenuIcon("Icons.CreatePR");
            create.IsEnabled = repo.Remotes.Count > 0;
            create.Click += (_, e) =>
            {
                if (repo.CanCreatePopup())
                    repo.ShowPopup(new ViewModels.AGitCreatePullRequest(repo, branch));
                e.Handled = true;
            };

            var submenu = new MenuItem();
            submenu.Header = App.Text("AGit");
            submenu.Icon = host.CreateMenuIcon("Icons.PullRequest");
            submenu.Items.Add(create);

            if (branch.AGitLink != null)
            {
                submenu.Items.Add(new MenuItem() { Header = "-" });
                foreach (var item in CreateItemsForTrackedPullRequest(host, repo, branch, repo.FindAGitRemote(branch)))
                    submenu.Items.Add(item);
            }

            return submenu;
        }

        /// <summary>
        ///     Items for a local branch that tracks a pull request: push to it, pull from it (current branch only),
        ///     open it in the browser and stop tracking it. Only the last one is available when the remote doesn't exist anymore.
        /// </summary>
        public static List<MenuItem> CreateItemsForTrackedPullRequest(Control host, ViewModels.Repository repo, Models.Branch branch, Models.Remote remote)
        {
            var link = branch.AGitLink;
            var number = link.Number;
            var isGitLab = link.Provider == Models.AGitProvider.GitLab;
            var items = new List<MenuItem>();

            if (remote != null)
            {
                if (link.CanPushDirectly)
                {
                    var push = new MenuItem();
                    push.Header = App.Text("AGit.PushToPullRequest", number);
                    push.Icon = host.CreateMenuIcon("Icons.Push");
                    push.Click += (_, e) =>
                    {
                        if (repo.CanCreatePopup())
                            repo.ShowPopup(new ViewModels.AGitPushToPullRequest(repo, branch, remote));
                        e.Handled = true;
                    };
                    items.Add(push);
                }

                if (branch.IsCurrent && !repo.IsBare)
                {
                    var pull = new MenuItem();
                    pull.Header = App.Text(isGitLab ? "AGit.GitLab.PullFromMergeRequest" : "AGit.PullFromPullRequest", number);
                    pull.Icon = host.CreateMenuIcon("Icons.Pull");
                    pull.Click += (_, e) =>
                    {
                        if (repo.CanCreatePopup())
                            repo.ShowPopup(new ViewModels.AGitPullFromPullRequest(repo, branch, remote));
                        e.Handled = true;
                    };
                    items.Add(pull);
                }

                if (remote.TryGetVisitURL(out var visitURL))
                {
                    var open = new MenuItem();
                    open.Header = App.Text(isGitLab ? "AGit.GitLab.OpenMergeRequest" : "AGit.OpenPullRequest", number);
                    open.Icon = host.CreateMenuIcon("Icons.OpenWith");
                    open.Click += (_, e) =>
                    {
                        Native.OS.OpenBrowser(Models.AGit.GetPullRequestWebURL(visitURL, number, link.Provider));
                        e.Handled = true;
                    };
                    items.Add(open);
                }
            }

            var stopTracking = new MenuItem();
            stopTracking.Header = App.Text(isGitLab ? "AGit.GitLab.StopTracking" : "AGit.StopTracking", number);
            stopTracking.Icon = host.CreateMenuIcon("Icons.Unlock");
            stopTracking.Click += async (_, e) =>
            {
                e.Handled = true;
                await repo.StopTrackingAGitPullRequestAsync(branch);
            };
            items.Add(stopTracking);

            return items;
        }
    }
}
