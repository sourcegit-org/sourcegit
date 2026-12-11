using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    // [wxd-gaming] 新增：分支剪裁弹窗里的一个可勾选项，对应远端的一个分支。
    // Tracked 表示本地已存在 refs/remotes/<remote>/<name>，决定应用时要不要删；Missing 只有真正读到远端后才能确定。
    // en: One checkbox row, i.e. one branch of a remote. Tracked means refs/remotes/<remote>/<name> exists
    // locally and decides whether applying has to delete it; Missing can only be known after a real read.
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

    // [wxd-gaming] 新增：一个远端的剪裁配置。仓库可以同时挂 github/gitee/gitlab 多个远端，各自独立勾选、独立读取、独立应用。
    // 默认只用本地数据渲染，读远端由用户点「重新读取」触发，并且可以随时取消。
    // en: Prune configuration of a single remote. One repository may carry github/gitee/gitlab at the same
    // time, so every group keeps its own selection, its own read and its own apply. It renders from local
    // data by default; reading the remote is user triggered and can be cancelled at any time.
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

        // 受筛选条件影响的可见项，勾选状态由 All 里的同一个对象承载，所以筛选不会丢选择。
        // en: The filterable view. Checkboxes live on the same objects as in All, so filtering can never
        // lose a selection.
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

        // 单次读远端的上限：分支列表本身很小，卡这么久基本就是链路有问题。
        // en: The ceiling of one remote read. The branch list is tiny, so taking this long means the link
        // itself is the problem.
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

            // 弱网下 ls-remote 可能一直挂着不返回，到点自己取消，界面不会永远停在「读取中」。
            // 看门狗跑在 UI 线程，所以和 FinishReload 之间没有竞态：换了下一次读取时 Cancellation 已经变了。
            // en: On a weak network ls-remote can hang forever, so a watchdog cancels it and the row never
            // stays in "Reading...". The watchdog runs on the UI thread, so it cannot race FinishReload -
            // a newer read simply carries another Cancellation instance.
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
                // 超时优先于「已停止」：看门狗也是走取消，但用户需要知道那是网络问题而不是自己按的。
                // en: The timeout wins over "Stopped", because the watchdog cancels too and the user has to
                // tell a network problem apart from their own click.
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

        // 读到远端列表后：本地知道但远端已没有的标成 Missing，远端新增的按白名单决定默认勾选。
        // en: After a remote list arrives: entries known locally but absent upstream become Missing, and
        // newly seen remote branches follow the refspec whitelist for their default check state.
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

        // 记下当前筛选词，重新排序时沿用同一份，避免读完远端后列表突然跳回全量。
        // en: Remember the active filter so a re-sort keeps it, instead of jumping back to the full list
        // right after a remote read.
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
                    // 自定义 refspec（例如拉取 PR 引用的那条）原样保留，不纳入剪裁。
                    // en: Keep any custom refspec (pull-request refs for example) untouched.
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

    // [wxd-gaming] 新增：按远端配置远程分支剪裁白名单。
    // 做法是把 remote.<name>.fetch 写成若干条显式 refspec（只拉勾选的分支），界面因此无需改动——被剪裁的远程跟踪 ref 本地根本不存在。
    // 注意显式 refspec 指向的分支若在上游被删掉，会让整条 fetch 直接 fatal 退出，所以应用前会补读一次远端，把已消失的分支落选并删掉本地 ref。
    // en: Allowlist based pruning of remote-tracking branches, per remote. remote.<name>.fetch is rewritten
    // into explicit refspecs that only fetch the checked branches, so no view code has to filter anything:
    // a pruned remote-tracking ref simply never exists locally. Note that an explicit refspec whose branch
    // was deleted upstream makes the whole fetch die with a fatal error, therefore the remote is re-read
    // before applying so vanished branches get deselected and their local refs removed.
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

            // 优先用内存里的分支树 + 现有 config 渲染，打开弹窗不联网。
            // en: Render from the in-memory branch tree plus the current config, so opening the dialog
            // never touches the network.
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
                // 还有分组在读就拒绝启动应用：两边会同时操作同一个 Cancellation，弱网下更容易撞上。
                // en: Refuse to start applying while any read is in flight - both sides would drive the
                // same Cancellation, which a weak network makes likely to collide.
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

            // 这里的 await 一律不写 ConfigureAwait(false)：后续要完成日志、刷新分支树，必须留在 UI 线程，
            // 跟 Fetch、DeleteBranch 等弹窗的 Sure 保持一致。InProgress 由 LauncherPage 统一维护。
            // en: None of the awaits below uses ConfigureAwait(false), because the continuation completes
            // the log and refreshes the branch tree, so it has to stay on the UI thread like Sure in Fetch
            // and DeleteBranch. LauncherPage owns InProgress, so this popup never assigns it.
            CanTerminate = true;
            _applying = new CancellationTokenSource();

            using var lockWatcher = _repo.LockWatcher();
            var log = _repo.CreateLog("Prune Branches");
            Use(log);

            // 没读过远端就写显式 refspec，可能引用上游已删除的分支，那会让这个远端以后每次 fetch 都 fatal。
            // 所以先补读一次；读不到的远端直接从写入名单里摘掉——宁可这次不剪裁，也不能写出坏配置。
            // en: Writing explicit refspecs without having read the remote can reference branches upstream
            // already deleted, which would make every later fetch of that remote fail fatally. So every
            // unsynced remote is re-read first, and one that cannot be read is dropped from the write list:
            // skipping this round is far better than storing a broken configuration.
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
                                // `branch -D -r` 只删本地的远程跟踪 ref，服务器上的分支不受影响，
                                // 上游还在的分支下次 fetch 会重新出现。
                                // en: `branch -D -r` removes the local remote-tracking ref only, never the
                                // branch on the server, so a still existing upstream branch reappears on the
                                // next fetch.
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

            // 有远端被跳过时把弹窗留着并说明原因，否则关掉以后用户根本不知道剪裁没生效。
            // 已经写好的分组保留原状，网络恢复后再点确定只会补做被跳过的部分。
            // en: Keep the dialog open and say why when a remote was skipped, because closing it would hide
            // the fact that nothing was applied for that remote. Groups already written stay as they are,
            // so a second click on a good network only redoes what was skipped.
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

                // 远端不可达时不能把已有条目判成 Missing，否则一次网络抖动就会误删本地跟踪 ref。
                // en: Never mark known entries as Missing when the remote was unreachable, otherwise one
                // network hiccup would delete local tracking refs.
                if (!cmd.IsReachable)
                {
                    group.FinishReload(false, true);
                    return;
                }

                group.Merge(names);
                group.FinishReload(true, false);
            });
        }

        // 应用阶段的补读：返回是否真读到了远端。读不到时调用方要跳过这个远端，退回本地数据写配置是不安全的。
        // 这里不写 ConfigureAwait(false)，因为回来后紧接着要改分组状态，得留在 UI 线程。
        // en: The pre-apply re-read, returning whether the remote was actually reachable. Falling back to
        // local data for the write is not safe, so the caller drops an unreadable remote. No
        // ConfigureAwait(false) here because the continuation updates the group status on the UI thread.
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
