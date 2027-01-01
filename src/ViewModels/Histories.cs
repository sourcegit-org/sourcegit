using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;

using Avalonia.Collections;
using Avalonia.Controls;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    public class Histories : ObservableObject
    {
        public bool IsLoading
        {
            get => _isLoading;
            set => SetProperty(ref _isLoading, value);
        }

        public bool IsSearchingCommits
        {
            get => _isSearchingCommits;
            set
            {
                if (value)
                    _repo.SelectedViewIndex = 0;
                else
                    _searchCommitContext.EndSearch();

                SetProperty(ref _isSearchingCommits, value);
            }
        }

        public SearchCommitContext SearchCommitContext
        {
            get => _searchCommitContext;
        }

        public bool EnableTopoOrder
        {
            get => _repo.UIStates.EnableTopoOrderInHistory;
            set
            {
                if (value != _repo.UIStates.EnableTopoOrderInHistory)
                {
                    _repo.UIStates.EnableTopoOrderInHistory = value;
                    _repo.RefreshCommits();
                }
            }
        }

        public bool CanToggleReflog
        {
            get => !_repo.UIStates.FocusOnCurrentBranch;
        }

        public bool IsAuthorColumnVisible
        {
            get => _repo.UIStates.IsAuthorColumnVisibleInHistory;
            set
            {
                if (_repo.UIStates.IsAuthorColumnVisibleInHistory != value)
                {
                    _repo.UIStates.IsAuthorColumnVisibleInHistory = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsSHAColumnVisible
        {
            get => _repo.UIStates.IsSHAColumnVisibleInHistory;
            set
            {
                if (_repo.UIStates.IsSHAColumnVisibleInHistory != value)
                {
                    _repo.UIStates.IsSHAColumnVisibleInHistory = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsAuthorTimeColumnVisible
        {
            get => _repo.UIStates.IsAuthorTimeColumnVisibleInHistory;
            set
            {
                if (_repo.UIStates.IsAuthorTimeColumnVisibleInHistory != value)
                {
                    _repo.UIStates.IsAuthorTimeColumnVisibleInHistory = value;
                    OnPropertyChanged();
                }
            }
        }

        public bool IsCommitTimeColumnVisible
        {
            get => _repo.UIStates.IsCommitTimeColumnVisibleInHistory;
            set
            {
                if (_repo.UIStates.IsCommitTimeColumnVisibleInHistory != value)
                {
                    _repo.UIStates.IsCommitTimeColumnVisibleInHistory = value;
                    OnPropertyChanged();
                }
            }
        }

        public List<Models.Commit> Commits
        {
            get => _commits;
            set
            {
                _allCommits = value ?? [];
                ApplyCollapse();
            }
        }

        public List<Models.Commit> AllCommits
        {
            get => _allCommits;
        }

        public bool IsMergeCollapseEnabled
        {
            get => !_repo.UIStates.HistoryShowFlags.HasFlag(Models.HistoryShowFlags.FirstParentOnly);
        }

        public Models.CommitGraph Graph
        {
            get => _graph;
            set => SetProperty(ref _graph, value);
        }

        public Models.CommitGraphHighlighting GraphHighlighting
        {
            get => _repo.UIStates.GraphHighlighting;
            set
            {
                if (_repo.UIStates.GraphHighlighting != value)
                {
                    _repo.UIStates.GraphHighlighting = value;
                    GenerateGraph(_commits);
                }
            }
        }

        public List<Models.Commit> SelectedCommits
        {
            get => _selectedCommits;
            set
            {
                var oldCount = _selectedCommits.Count;
                if (SetProperty(ref _selectedCommits, value) && oldCount + value.Count > 0)
                    PostSelectedCommitsChanged();
            }
        }

        public object DetailContext
        {
            get => _detailContext;
            set
            {
                if (SetProperty(ref _detailContext, value))
                    OnPropertyChanged(nameof(IsOpenAsStandaloneVisible));
            }
        }

        public Models.Bisect Bisect
        {
            get => _bisect;
            private set => SetProperty(ref _bisect, value);
        }

        public Models.Branch CurrentBranch
        {
            get => _currentBranch;
            set => SetProperty(ref _currentBranch, value);
        }

        public bool HasSingleRemote
        {
            get => _hasSingleRemote;
            set => SetProperty(ref _hasSingleRemote, value);
        }

        public AvaloniaList<Models.IssueTracker> IssueTrackers
        {
            get => _repo.IssueTrackers;
        }

        public GridLength LeftArea
        {
            get => _leftArea;
            set => SetProperty(ref _leftArea, value);
        }

        public GridLength RightArea
        {
            get => _rightArea;
            set => SetProperty(ref _rightArea, value);
        }

        public GridLength TopArea
        {
            get => _topArea;
            set => SetProperty(ref _topArea, value);
        }

        public GridLength BottomArea
        {
            get => _isCollapseDetails ? new GridLength(28, GridUnitType.Pixel) : _bottomArea;
            set
            {
                if (!Preferences.Instance.UseTwoColumnsLayoutInHistories && !_isCollapseDetails)
                    SetProperty(ref _bottomArea, value);
            }
        }

        public double AuthorColumnWidth
        {
            get => _repo.UIStates.AuthorColumnWidth;
            set => _repo.UIStates.AuthorColumnWidth = value;
        }

        public bool IsOpenAsStandaloneVisible
        {
            get => DetailContext is CommitDetail or RevisionCompare;
        }

        public bool IsCollapseDetails
        {
            get => _isCollapseDetails;
            set
            {
                if (!Preferences.Instance.UseTwoColumnsLayoutInHistories && SetProperty(ref _isCollapseDetails, value))
                {
                    OnPropertyChanged(nameof(TopArea));
                    OnPropertyChanged(nameof(BottomArea));
                }
            }
        }

        public Histories(Repository repo)
        {
            _repo = repo;
            _commitDetailSharedData = new CommitDetailSharedData();
            _searchCommitContext = new SearchCommitContext(repo.FullPath, this);
        }

        public bool HasShowFlag(Models.HistoryShowFlags flag)
        {
            return _repo.UIStates.HistoryShowFlags.HasFlag(flag);
        }

        public void ToggleShowFlag(Models.HistoryShowFlags flag)
        {
            if (HasShowFlag(flag))
                _repo.UIStates.HistoryShowFlags -= flag;
            else
                _repo.UIStates.HistoryShowFlags |= flag;
            _repo.RefreshCommits();
        }

        public Models.BisectState UpdateBisectInfo()
        {
            var test = Path.Combine(_repo.GitDir, "BISECT_START");
            if (!File.Exists(test))
            {
                Bisect = null;
                return Models.BisectState.None;
            }

            var head = new Commands.QueryRevisionByRefName(_repo.FullPath, "HEAD").GetResult();
            var info = new Models.Bisect();
            var markedHead = false;
            var dir = Path.Combine(_repo.GitDir, "refs", "bisect");
            if (Directory.Exists(dir))
            {
                var files = new DirectoryInfo(dir).GetFiles();
                foreach (var file in files)
                {
                    var sha = File.ReadAllText(file.FullName).Trim();
                    if (!markedHead)
                        markedHead = head.Equals(sha, StringComparison.Ordinal);

                    if (file.Name.StartsWith("bad"))
                        info.Bads.Add(sha);
                    else if (file.Name.StartsWith("good"))
                        info.Goods.Add(sha);
                    else if (file.Name.StartsWith("skip"))
                        info.Skipped.Add(sha);
                }
            }

            Bisect = info;

            if (info.Bads.Count == 0)
                return Models.BisectState.WaitingForFirstBad;

            if (markedHead)
                return Models.BisectState.WaitingForCheckoutAnother;

            if (info.Goods.Count == 0)
                return Models.BisectState.WaitingForFirstGood;

            return Models.BisectState.WaitingForMark;
        }

        public void SetMergeCollapsed(Models.Commit merge, bool collapsed)
        {
            if (!IsMergeCollapseEnabled || merge == null || merge.Parents.Count < 2 || merge.IsMergeCollapsed == collapsed)
                return;

            SetMergeToggle(merge.SHA, collapsed);
            ApplyCollapse();
        }

        public void ToggleMergeCollapsed(Models.Commit merge)
        {
            if (merge != null)
                SetMergeCollapsed(merge, !merge.IsMergeCollapsed);
        }

        public void CollapseAllMerges()
        {
            SetCollapseAllMerges(true);
        }

        public void ExpandAllMerges()
        {
            SetCollapseAllMerges(false);
        }

        public void NavigateTo(string commitSHA)
        {
            var commit = _allCommits.Find(x => x.SHA.StartsWith(commitSHA, StringComparison.Ordinal));
            if (commit != null)
            {
                if (_collapseResult.Hidden.Contains(commit.SHA))
                {
                    // Expand the collapsed merges that hide this commit (outer merges first, then nested ones).
                    // Work on a local copy of the state, then refresh the list and the graph only once.
                    var collapsed = BuildCollapsedMerges();
                    var result = _collapseResult;
                    for (var i = 0; i < MaxToggledMerges && result.Owner.TryGetValue(commit.SHA, out var ownerSHA); i++)
                    {
                        if (!collapsed.Remove(ownerSHA))
                            break;

                        SetMergeToggle(ownerSHA, false);
                        result = ComputeCollapse(collapsed);
                    }

                    ApplyCollapse();
                }

                if (!_collapseResult.Hidden.Contains(commit.SHA))
                {
                    SelectedCommits = [commit];
                    return;
                }
            }

            NavigateToUnloadedCommit(commitSHA);
        }

        private void SetMergeToggle(string sha, bool collapsed)
        {
            var states = _repo.UIStates;
            var toggled = states.ToggledMerges;
            toggled.Remove(sha);

            if (collapsed != states.CollapseAllMerges)
            {
                toggled.Add(sha);
                if (toggled.Count > MaxToggledMerges)
                {
                    // Drop the merges that are no longer loaded first. Only then drop the oldest entries.
                    var loaded = new HashSet<string>(_allCommits.Count);
                    foreach (var c in _allCommits)
                        loaded.Add(c.SHA);

                    toggled.RemoveAll(x => !loaded.Contains(x));
                    if (toggled.Count > MaxToggledMerges)
                        toggled.RemoveRange(0, toggled.Count - MaxToggledMerges);
                }
            }
        }

        private void NavigateToUnloadedCommit(string commitSHA)
        {
            Task.Run(async () =>
            {
                var c = await new Commands.QuerySingleCommit(_repo.FullPath, commitSHA)
                    .GetResultAsync()
                    .ConfigureAwait(false);

                Dispatcher.UIThread.Post(() =>
                {
                    _ignoreSelectionChange = true;
                    SelectedCommits = [];

                    if (_detailContext is CommitDetail detail)
                    {
                        detail.Commit = c;
                    }
                    else
                    {
                        var commitDetail = new CommitDetail(_repo, _commitDetailSharedData);
                        commitDetail.Commit = c;
                        DetailContext = commitDetail;
                    }

                    _ignoreSelectionChange = false;
                });
            });
        }

        public async Task<Models.Commit> GetCommitAsync(string sha)
        {
            return await new Commands.QuerySingleCommit(_repo.FullPath, sha)
                .GetResultAsync()
                .ConfigureAwait(false);
        }

        public void CheckoutCommitDetached(Models.Commit c)
        {
            if (!c.IsCurrentHead && _repo.CanCreatePopup())
                _repo.ShowPopup(new CheckoutDetached(_repo, c));
        }

        public async Task<bool> CheckoutBranchByDecoratorAsync(Models.Decorator decorator)
        {
            if (decorator == null)
                return false;

            if (decorator.Type == Models.DecoratorType.CurrentBranchHead ||
                decorator.Type == Models.DecoratorType.CurrentCommitHead)
                return true;

            if (decorator.Type == Models.DecoratorType.LocalBranchHead)
            {
                var b = _repo.Branches.Find(x => x.Name == decorator.Name);
                if (b == null)
                    return false;

                await _repo.CheckoutBranchAsync(b);
                return true;
            }

            if (decorator.Type == Models.DecoratorType.RemoteBranchHead)
            {
                var rb = _repo.Branches.Find(x => x.FriendlyName == decorator.Name);
                if (rb == null)
                    return false;

                var lb = _repo.Branches.Find(x => x.IsLocal && x.Upstream == rb.FullName);
                if (lb == null || lb.Ahead.Count > 0)
                {
                    if (_repo.CanCreatePopup())
                        _repo.ShowPopup(new CreateBranch(_repo, rb));
                }
                else if (lb.Behind.Count > 0)
                {
                    if (_repo.CanCreatePopup())
                        _repo.ShowPopup(new CheckoutAndFastForward(_repo, lb, rb));
                }
                else if (!lb.IsCurrent)
                {
                    await _repo.CheckoutBranchAsync(lb);
                }

                return true;
            }

            return false;
        }

        public async Task CheckoutBranchByCommitAsync(Models.Commit commit)
        {
            if (commit.IsCurrentHead)
                return;

            Models.Branch firstRemoteBranch = null;
            foreach (var d in commit.Decorators)
            {
                if (d.Type == Models.DecoratorType.LocalBranchHead)
                {
                    var b = _repo.Branches.Find(x => x.Name == d.Name);
                    if (b == null)
                        continue;

                    await _repo.CheckoutBranchAsync(b);
                    return;
                }

                if (d.Type == Models.DecoratorType.RemoteBranchHead)
                {
                    var rb = _repo.Branches.Find(x => x.FriendlyName == d.Name);
                    if (rb == null)
                        continue;

                    var lb = _repo.Branches.Find(x => x.IsLocal && x.Upstream == rb.FullName);
                    if (lb != null && lb.Behind.Count > 0 && lb.Ahead.Count == 0)
                    {
                        if (_repo.CanCreatePopup())
                            _repo.ShowPopup(new CheckoutAndFastForward(_repo, lb, rb));
                        return;
                    }

                    firstRemoteBranch ??= rb;
                }
            }

            if (_repo.CanCreatePopup())
            {
                if (firstRemoteBranch != null)
                    _repo.ShowPopup(new CreateBranch(_repo, firstRemoteBranch));
                else if (!_repo.IsBare)
                    _repo.ShowPopup(new CheckoutDetached(_repo, commit));
            }
        }

        public async Task CherryPickAsync(Models.Commit commit)
        {
            if (_repo.CanCreatePopup())
            {
                if (commit.Parents.Count <= 1)
                {
                    _repo.ShowPopup(new CherryPick(_repo, [commit]));
                }
                else
                {
                    var parents = new List<Models.Commit>();
                    foreach (var sha in commit.Parents)
                    {
                        var parent = _allCommits.Find(x => x.SHA.Equals(sha, StringComparison.Ordinal));
                        if (parent == null)
                            parent = await new Commands.QuerySingleCommit(_repo.FullPath, sha).GetResultAsync();

                        if (parent != null)
                            parents.Add(parent);
                    }

                    _repo.ShowPopup(new CherryPick(_repo, commit, parents));
                }
            }
        }

        public async Task<string> GetCommitFullMessageAsync(Models.Commit commit)
        {
            return await new Commands.QueryCommitFullMessage(_repo.FullPath, commit.SHA)
                .GetResultAsync()
                .ConfigureAwait(false);
        }

        public async Task<Models.Commit> CompareWithHeadAsync(Models.Commit commit)
        {
            var head = _allCommits.Find(x => x.IsCurrentHead);
            if (head == null)
            {
                _searchCommitContext.Selected = null;
                head = await new Commands.QuerySingleCommit(_repo.FullPath, "HEAD").GetResultAsync();
                if (head != null)
                    DetailContext = new RevisionCompare(_repo, commit, head);

                return null;
            }

            return head;
        }

        public void CompareWithWorktree(Models.Commit commit)
        {
            DetailContext = new RevisionCompare(_repo, commit, null);
        }

        private void PostCommitsChanged()
        {
            if (_selectedCommits.Count == 0)
                return;

            if (_commits.Count == 0 || _selectedCommits.Count > 20)
            {
                SelectedCommits = [];
                return;
            }

            // A selected commit hidden by a collapsed merge is replaced by that merge.
            var set = new HashSet<string>();
            foreach (var c in _selectedCommits)
                set.Add(_collapseResult.Owner.TryGetValue(c.SHA, out var owner) ? owner : c.SHA);

            var selected = new List<Models.Commit>();
            foreach (var c in _commits)
            {
                if (set.Contains(c.SHA))
                {
                    selected.Add(c);
                    set.Remove(c.SHA);
                    if (set.Count == 0)
                        break;
                }
            }

            SelectedCommits = selected;
        }

        private void PostSelectedCommitsChanged()
        {
            if (_ignoreSelectionChange)
                return;

            if (_selectedCommits.Count == 0)
            {
                _searchCommitContext.Selected = null;
                DetailContext = Models.Null.Instance;
            }
            else if (_selectedCommits.Count == 1)
            {
                var c = _selectedCommits[0];
                if (_isSearchingCommits)
                {
                    if (_searchCommitContext.Selected == null || !_searchCommitContext.Selected.SHA.Equals(c.SHA, StringComparison.Ordinal))
                        _searchCommitContext.Selected = _searchCommitContext.Results?.Find(x => x.SHA.Equals(c.SHA, StringComparison.Ordinal));
                }

                if (_detailContext is CommitDetail detail)
                    detail.Commit = c;
                else
                    DetailContext = new CommitDetail(_repo, _commitDetailSharedData) { Commit = c };
            }
            else if (_selectedCommits.Count == 2)
            {
                _searchCommitContext.Selected = null;

                if (_detailContext is RevisionCompare compare)
                    compare.SetTargets(_selectedCommits[1], _selectedCommits[0]);
                else
                    DetailContext = new RevisionCompare(_repo, _selectedCommits[1], _selectedCommits[0]);
            }
            else
            {
                _searchCommitContext.Selected = null;
                DetailContext = new Models.Count(_selectedCommits.Count);
            }

            if (!_isApplyingCollapse && _repo.UIStates.GraphHighlighting >= Models.CommitGraphHighlighting.SelectedCommitsOnly)
                GenerateGraph(_commits);
        }

        private void SetCollapseAllMerges(bool collapse)
        {
            if (!IsMergeCollapseEnabled)
                return;

            _repo.UIStates.CollapseAllMerges = collapse;
            _repo.UIStates.ToggledMerges.Clear();
            ApplyCollapse();
        }

        private HashSet<string> BuildCollapsedMerges()
        {
            var states = _repo.UIStates;
            var collapsed = new HashSet<string>();
            if (IsMergeCollapseEnabled)
            {
                var toggled = new HashSet<string>(states.ToggledMerges);
                foreach (var c in _allCommits)
                {
                    if (c.Parents.Count > 1 && (states.CollapseAllMerges ^ toggled.Contains(c.SHA)))
                        collapsed.Add(c.SHA);
                }
            }

            return collapsed;
        }

        private Models.MergeCollapseResult ComputeCollapse(HashSet<string> collapsed)
        {
            if (collapsed.Count == 0)
                return s_noCollapse;

            var shas = new List<string>(_allCommits.Count);
            var parents = new List<List<string>>(_allCommits.Count);
            foreach (var c in _allCommits)
            {
                shas.Add(c.SHA);
                parents.Add(c.Parents);
            }

            var head = _allCommits.Find(x => x.IsCurrentHead)?.SHA;
            return Models.MergeCollapse.Compute(shas, parents, collapsed, head);
        }

        private void ApplyCollapse()
        {
            var collapsed = BuildCollapsedMerges();
            _collapseResult = ComputeCollapse(collapsed);

            List<Models.Commit> visible;
            if (_collapseResult.Hidden.Count == 0)
            {
                visible = _allCommits;
            }
            else
            {
                visible = new List<Models.Commit>(_allCommits.Count - _collapseResult.Hidden.Count);
                foreach (var c in _allCommits)
                {
                    if (!_collapseResult.Hidden.Contains(c.SHA))
                        visible.Add(c);
                }
            }

            foreach (var c in _allCommits)
            {
                if (c.Parents.Count < 2)
                    continue;

                c.IsMergeCollapsed = collapsed.Contains(c.SHA);
                c.CollapsedCount = _collapseResult.Count.TryGetValue(c.SHA, out var n) ? n : 0;
            }

            _collapsedMerges = collapsed;

            // Update the selection first, then generate the graph once with the final selection.
            _isApplyingCollapse = true;
            try
            {
                if (SetProperty(ref _commits, visible, nameof(Commits)))
                    PostCommitsChanged();
            }
            finally
            {
                _isApplyingCollapse = false;
            }

            GenerateGraph(visible);
        }

        private void GenerateGraph(List<Models.Commit> commits)
        {
            var firstParentOnly = _repo.UIStates.HistoryShowFlags.HasFlag(Models.HistoryShowFlags.FirstParentOnly);
            var highlighting = _repo.UIStates.GraphHighlighting;
            var extraHeads = new HashSet<string>();

            if (highlighting >= Models.CommitGraphHighlighting.SelectedCommitsOnly)
            {
                foreach (var c in _selectedCommits)
                    extraHeads.Add(c.SHA);
            }

            Graph = Models.CommitGraph.Generate(commits, firstParentOnly, _collapsedMerges, _collapseResult.Hidden, highlighting, extraHeads);
        }

        private Repository _repo = null;
        private Models.Branch _currentBranch = null;
        private bool _hasSingleRemote = false;
        private CommitDetailSharedData _commitDetailSharedData = null;
        private bool _isLoading = true;
        private const int MaxToggledMerges = 500;
        private static readonly Models.MergeCollapseResult s_noCollapse = new();

        private List<Models.Commit> _allCommits = [];
        private List<Models.Commit> _commits = [];
        private HashSet<string> _collapsedMerges = [];
        private Models.MergeCollapseResult _collapseResult = s_noCollapse;
        private bool _isApplyingCollapse = false;
        private Models.CommitGraph _graph = null;
        private List<Models.Commit> _selectedCommits = [];
        private Models.Bisect _bisect = null;
        private object _detailContext = Models.Null.Instance;
        private bool _ignoreSelectionChange = false;

        private bool _isSearchingCommits = false;
        private SearchCommitContext _searchCommitContext = null;

        private GridLength _leftArea = new(1, GridUnitType.Star);
        private GridLength _rightArea = new(1, GridUnitType.Star);
        private GridLength _topArea = new(1, GridUnitType.Star);
        private GridLength _bottomArea = new(1, GridUnitType.Star);
        private bool _isCollapseDetails = false;
    }
}
