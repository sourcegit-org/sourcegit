using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    // One checkbox row, i.e. one branch of a remote.
    public class BranchPruneItem : ObservableObject
    {
        public string Name
        {
            get;
        }

        public bool Kept
        {
            get => _kept;
            set => SetProperty(ref _kept, value);
        }

        public bool Tracked
        {
            get;
        }

        public bool Missing
        {
            get => _missing;
            internal set => SetProperty(ref _missing, value);
        }

        public BranchPruneItem(string name, bool kept, bool tracked)
        {
            Name = name;
            _kept = kept;
            Tracked = tracked;
        }

        private bool _kept;
        private bool _missing = false;
    }

    // Prune configuration of a single remote. A repository may carry several, so each group keeps its own
    // selection, read and apply.
    public class BranchPruneRemote : ObservableObject
    {
        public Models.Remote Remote
        {
            get;
        }

        public string Name => Remote.Name;

        public bool FetchAll
        {
            get => _fetchAll;
            set => SetProperty(ref _fetchAll, value);
        }

        public bool IsLoading
        {
            get => _isLoading;
            private set => SetProperty(ref _isLoading, value);
        }

        public string Status
        {
            get => _status;
            private set => SetProperty(ref _status, value);
        }

        // Checkboxes live on the same objects as in All, so filtering can never lose a selection.
        public List<BranchPruneItem> Items
        {
            get => _items;
            private set => SetProperty(ref _items, value);
        }

        internal readonly List<BranchPruneItem> All = [];
        internal List<string> Configured = [];
        internal List<string> Preserved = [];
        internal HashSet<string> ConfigKept = new(StringComparer.Ordinal);
        internal bool Synced = false;
        internal bool TimedOut = false;
        internal CancellationTokenSource Cancellation = null;

        private static readonly TimeSpan READ_TIMEOUT = TimeSpan.FromSeconds(30);

        public BranchPruneRemote(Models.Remote remote)
        {
            Remote = remote;
        }

        public void CheckAll(bool kept)
        {
            foreach (var item in Items)
            {
                if (!item.Missing)
                    item.Kept = kept;
            }
        }

        public void Invert()
        {
            foreach (var item in Items)
            {
                if (!item.Missing)
                    item.Kept = !item.Kept;
            }
        }

        public void StartReload()
        {
            if (IsLoading)
                return;

            IsLoading = true;
            TimedOut = false;
            Status = App.Text("BranchPrune.Status.Loading");
            Cancellation = new CancellationTokenSource();

            // ls-remote can hang forever on a weak network, so a watchdog cancels it. It runs on the UI
            // thread, so it cannot race FinishReload.
            var cts = Cancellation;
            DispatcherTimer.RunOnce(() =>
            {
                if (!ReferenceEquals(cts, Cancellation) || !IsLoading)
                    return;

                TimedOut = true;
                cts.CancelAsync();
            }, READ_TIMEOUT);
        }

        public void FinishReload(bool ok, bool unreachable)
        {
            Cancellation?.Dispose();
            Cancellation = null;

            IsLoading = false;
            if (!ok)
            {
                // The watchdog cancels too, so the timeout has to win over "Stopped".
                var key = TimedOut ? "BranchPrune.Status.Timeout" : (unreachable ? "BranchPrune.Status.Unreachable" : "BranchPrune.Status.Canceled");
                Status = App.Text(key);
                TimedOut = false;
                return;
            }

            Synced = true;
            Status = App.Text("BranchPrune.Status.Synced");
        }

        internal void Reset(List<string> refspecs, HashSet<string> tracked)
        {
            Configured = refspecs;

            var parsed = Parse(refspecs, Name);
            Preserved = parsed.Preserved;
            ConfigKept = parsed.Kept;
            FetchAll = parsed.All;
            Synced = false;
            Status = App.Text("BranchPrune.Status.Local");

            All.Clear();
            foreach (var name in parsed.Kept)
                All.Add(new BranchPruneItem(name, true, tracked.Contains(name)));

            foreach (var name in tracked)
            {
                if (!parsed.Kept.Contains(name))
                    All.Add(new BranchPruneItem(name, parsed.All, true));
            }

            Resort();
        }

        internal void Merge(List<string> names)
        {
            var remote = new HashSet<string>(names, StringComparer.Ordinal);
            var known = new HashSet<string>(StringComparer.Ordinal);

            foreach (var item in All)
            {
                known.Add(item.Name);
                item.Missing = !remote.Contains(item.Name);
            }

            foreach (var name in names)
            {
                if (known.Add(name))
                    All.Add(new BranchPruneItem(name, FetchAll || ConfigKept.Contains(name), false));
            }

            Resort();
        }

        private void Resort()
        {
            All.Sort((x, y) => string.CompareOrdinal(x.Name, y.Name));
            ApplyFilter(_filter);
        }

        internal void ApplyFilter(string filter)
        {
            _filter = filter;

            if (string.IsNullOrEmpty(filter))
            {
                Items = [.. All];
                return;
            }

            var rs = new List<BranchPruneItem>();
            foreach (var item in All)
            {
                if (item.Name.IndexOf(filter, StringComparison.OrdinalIgnoreCase) >= 0)
                    rs.Add(item);
            }

            Items = rs;
        }

        private static Refspecs Parse(List<string> refspecs, string remote)
        {
            var rs = new Refspecs();
            var wildcard = $"+refs/heads/*:refs/remotes/{remote}/*";

            foreach (var spec in refspecs)
            {
                if (spec.Equals(wildcard, StringComparison.Ordinal))
                {
                    rs.All = true;
                    continue;
                }

                var src = spec.StartsWith('+') ? spec.Substring(1) : spec;
                var parts = src.Split(':', 2);
                if (parts.Length == 2 &&
                    parts[0].StartsWith("refs/heads/", StringComparison.Ordinal) &&
                    !parts[0].Contains('*', StringComparison.Ordinal) &&
                    parts[1].Equals($"refs/remotes/{remote}/{parts[0].Substring(11)}", StringComparison.Ordinal))
                {
                    rs.Kept.Add(parts[0].Substring(11));
                }
                else
                {
                    // Keep any custom refspec (pull-request refs for example) untouched.
                    rs.Preserved.Add(spec);
                }
            }

            return rs;
        }

        private bool _fetchAll = false;
        private bool _isLoading = false;
        private string _filter = string.Empty;
        private string _status = string.Empty;
        private List<BranchPruneItem> _items = [];

        private class Refspecs
        {
            public bool All = false;
            public List<string> Preserved = [];
            public HashSet<string> Kept = new(StringComparer.Ordinal);
        }
    }

    // Rewrites remote.<name>.fetch into explicit refspecs that only fetch the checked branches, so a
    // pruned remote-tracking ref never exists locally instead of being filtered out of the views.
    public class BranchPrune : Popup
    {
        public List<BranchPruneRemote> Groups => _groups;

        public string Filter
        {
            get => _filter;
            set
            {
                if (SetProperty(ref _filter, value))
                {
                    foreach (var group in _groups)
                        group.ApplyFilter(value);
                }
            }
        }

        public string Hint
        {
            get => _hint;
            private set => SetProperty(ref _hint, value);
        }

        public BranchPrune(Repository repo)
        {
            _repo = repo;

            foreach (var remote in repo.Remotes)
                _groups.Add(new BranchPruneRemote(remote));

            if (_groups.Count == 0)
                Hint = App.Text("BranchPrune.Hint.NoRemote");

            // Opening the dialog never touches the network: it renders from the branch tree and the config.
            var tracked = new Dictionary<string, HashSet<string>>(StringComparer.Ordinal);
            foreach (var b in repo.Branches)
            {
                if (b.IsLocal)
                    continue;

                if (!tracked.TryGetValue(b.Remote, out var names))
                    tracked[b.Remote] = names = new HashSet<string>(StringComparer.Ordinal);

                names.Add(b.Name);
            }

            _ = LoadAsync(tracked);
        }

        public override void Cleanup()
        {
            base.Cleanup();
            CancelAll();
        }

        public override void Terminate()
        {
            CancelAll();
        }

        public void Reload(BranchPruneRemote group)
        {
            if (group.IsLoading)
                return;

            group.StartReload();
            _ = ReloadAsync(group);
        }

        public void ReloadAll()
        {
            foreach (var group in _groups)
                Reload(group);
        }

        public void CancelReload(BranchPruneRemote group)
        {
            _ = group.Cancellation?.CancelAsync();
        }

        public override async Task<bool> Sure()
        {
            if (_groups.Count == 0)
                return false;

            Hint = string.Empty;

            var plan = new List<BranchPruneRemote>();
            foreach (var group in _groups)
            {
                // Both sides would drive the same Cancellation, so refuse to apply during a read.
                if (group.IsLoading)
                {
                    Hint = App.Text("BranchPrune.Hint.Busy");
                    return false;
                }

                if (!group.FetchAll && CountKept(group) == 0 && group.All.Count > 0)
                {
                    Hint = string.Format(App.Text("BranchPrune.Hint.Empty"), group.Name);
                    return false;
                }

                if (!SameAsConfig(group))
                    plan.Add(group);
            }

            if (plan.Count == 0)
            {
                Hint = App.Text("BranchPrune.Hint.NoChange");
                return false;
            }

            // No ConfigureAwait(false): the continuation completes the log and refreshes the branch tree,
            // so it must stay on the UI thread, like Sure in Fetch and DeleteBranch.
            CanTerminate = true;
            _applying = new CancellationTokenSource();

            using var lockWatcher = _repo.LockWatcher();
            var log = _repo.CreateLog("Prune Branches");
            Use(log);

            // An explicit refspec naming a branch deleted upstream makes every later fetch of that remote
            // fail fatally, so unsynced remotes are re-read first and unreadable ones are left untouched.
            var write = new List<BranchPruneRemote>();
            var skipped = new List<string>();
            foreach (var group in plan)
            {
                if (!group.FetchAll && !group.Synced)
                {
                    ProgressDescription = string.Format(App.Text("BranchPrune.Progress.Read"), group.Name);
                    if (!await ReadAsync(group, _applying.Token))
                    {
                        if (!_applying.IsCancellationRequested)
                            skipped.Add(group.Name);

                        continue;
                    }
                }

                write.Add(group);
            }

            var token = _applying.Token;
            if (!token.IsCancellationRequested)
            {
                foreach (var group in write)
                {
                    var key = $"remote.{group.Name}.fetch";
                    var succeed = await new Commands.Config(_repo.FullPath)
                        .Use(log)
                        .ReplaceAllAsync(key, BuildRefspecs(group));

                    if (!succeed || token.IsCancellationRequested)
                        continue;

                    if (!group.FetchAll)
                    {
                        foreach (var item in group.All)
                        {
                            if (item.Tracked && (!item.Kept || item.Missing))
                            {
                                // `branch -D -r` only removes the local tracking ref, never the server branch.
                                await new Commands.Branch(_repo.FullPath, item.Name)
                                    .Use(log)
                                    .DeleteRemoteAsync(group.Name, true);
                            }
                        }
                    }

                    ProgressDescription = string.Format(App.Text("BranchPrune.Progress.Fetch"), group.Name);
                    await new Commands.Fetch(_repo.FullPath, group.Remote, _repo.UIStates.FetchWithoutTags, _repo.UIStates.EnableForceOnFetch)
                        .WithCancellation(token)
                        .Use(log)
                        .ExecAsync();

                    if (token.IsCancellationRequested)
                        break;
                }
            }

            log.Complete();

            CanTerminate = false;

            _applying?.Dispose();
            _applying = null;

            _repo.MarkBranchesDirtyManually();

            // Stay open when something was skipped, so the unapplied remote is not silently swallowed.
            if (skipped.Count > 0)
            {
                Hint = string.Format(App.Text("BranchPrune.Hint.Skipped"), string.Join(", ", skipped));
                return false;
            }

            return true;
        }

        private async Task LoadAsync(Dictionary<string, HashSet<string>> tracked)
        {
            var configs = new List<List<string>>(_groups.Count);
            foreach (var group in _groups)
            {
                var key = $"remote.{group.Name}.fetch";
                configs.Add(await new Commands.Config(_repo.FullPath).GetAllAsync(key).ConfigureAwait(false));
            }

            Dispatcher.UIThread.Post(() =>
            {
                for (int i = 0; i < _groups.Count; i++)
                {
                    var group = _groups[i];
                    group.Reset(configs[i], tracked.TryGetValue(group.Name, out var names) ? names : new HashSet<string>(StringComparer.Ordinal));
                }
            });
        }

        private async Task ReloadAsync(BranchPruneRemote group)
        {
            var token = group.Cancellation.Token;
            var cmd = new Commands.LsRemoteBranches(_repo.FullPath, group.Remote);
            var names = await cmd.GetResultAsync(token).ConfigureAwait(false);

            Dispatcher.UIThread.Post(() =>
            {
                if (token.IsCancellationRequested)
                {
                    group.FinishReload(false, false);
                    return;
                }

                // An unreachable remote must not mark entries Missing, or one hiccup deletes local refs.
                if (!cmd.IsReachable)
                {
                    group.FinishReload(false, true);
                    return;
                }

                group.Merge(names);
                group.FinishReload(true, false);
            });
        }

        private async Task<bool> ReadAsync(BranchPruneRemote group, CancellationToken token)
        {
            group.StartReload();
            var cmd = new Commands.LsRemoteBranches(_repo.FullPath, group.Remote);
            var names = await cmd.GetResultAsync(token);

            if (cmd.IsReachable)
                group.Merge(names);

            group.FinishReload(cmd.IsReachable, !cmd.IsReachable);
            return cmd.IsReachable;
        }

        private void CancelAll()
        {
            foreach (var group in _groups)
                _ = group.Cancellation?.CancelAsync();

            _ = _applying?.CancelAsync();
        }

        private static int CountKept(BranchPruneRemote group)
        {
            var count = 0;
            foreach (var item in group.All)
            {
                if (item.Kept && !item.Missing)
                    count++;
            }

            return count;
        }

        private static bool SameAsConfig(BranchPruneRemote group)
        {
            var refspecs = BuildRefspecs(group);
            if (refspecs.Count != group.Configured.Count)
                return false;

            var configured = new HashSet<string>(group.Configured, StringComparer.Ordinal);
            foreach (var spec in refspecs)
            {
                if (!configured.Contains(spec))
                    return false;
            }

            return true;
        }

        private static List<string> BuildRefspecs(BranchPruneRemote group)
        {
            var refspecs = new List<string>(group.Preserved);
            if (group.FetchAll)
            {
                refspecs.Add($"+refs/heads/*:refs/remotes/{group.Name}/*");
            }
            else
            {
                foreach (var item in group.All)
                {
                    if (item.Kept && !item.Missing)
                        refspecs.Add($"+refs/heads/{item.Name}:refs/remotes/{group.Name}/{item.Name}");
                }
            }

            return refspecs;
        }

        private readonly Repository _repo = null;
        private readonly List<BranchPruneRemote> _groups = [];
        private string _filter = string.Empty;
        private string _hint = string.Empty;
        private CancellationTokenSource _applying = null;
    }
}
