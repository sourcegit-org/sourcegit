using System.IO;

using Avalonia.Collections;

using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    /// <summary>
    ///     Node of the left-side project tree. Four kinds of nodes exist:
    ///     project (container), directory (only kept when it leads to repositories),
    ///     repository (double-click opens a regular repository tab) and file (lives in the
    ///     lazily built file layer below a repository and only ever opens externally).
    /// </summary>
    public class ProjectTreeNode : ObservableObject
    {
        public string Name
        {
            get => _name;
            set => SetProperty(ref _name, value);
        }

        public string FullPath
        {
            get => _fullPath;
            set => SetProperty(ref _fullPath, value);
        }

        public bool IsProject
        {
            get;
            set;
        } = false;

        public bool IsRepository
        {
            get => _isRepository;
            set
            {
                if (SetProperty(ref _isRepository, value))
                {
                    OnPropertyChanged(nameof(IsDirectory));
                    OnPropertyChanged(nameof(IsRepositoryDirty));
                    OnPropertyChanged(nameof(HasDirtyChildren));
                }
            }
        }

        /// <summary>
        ///     An intermediate directory: neither the project container, a repository nor a file.
        ///     Used by the view to pick the folder icon instead of the repository icon.
        /// </summary>
        public bool IsDirectory
        {
            get => !IsProject && !_isRepository && !_isFile;
        }

        /// <summary>
        ///     A real file below a repository. Such a node never opens a tab: it exists so the
        ///     working copy can be browsed in place, and the only action on it is the context
        ///     menu handing the path to an external program.
        /// </summary>
        public bool IsFile
        {
            get => _isFile;
            set
            {
                if (SetProperty(ref _isFile, value))
                    OnPropertyChanged(nameof(IsDirectory));
            }
        }

        /// <summary>
        ///     True for every node that belongs to the file layer of a repository (both the
        ///     derived directories and the files themselves). Such nodes are created lazily,
        ///     are never persisted in projects.json and are skipped by "expand/collapse all".
        /// </summary>
        public bool InFileLayer
        {
            get;
            set;
        } = false;

        /// <summary>Repository this file-layer node belongs to; null outside the file layer.</summary>
        public string RepositoryPath
        {
            get;
            set;
        } = string.Empty;

        public bool IsExpanded
        {
            get => _isExpanded;
            set
            {
                if (SetProperty(ref _isExpanded, value) && value)
                    _ = LoadFileLayerAsync();
            }
        }

        public ProjectTreeNode Parent
        {
            get;
            set;
        } = null;

        public Models.Project Project
        {
            get;
            set;
        } = null;

        public AvaloniaList<ProjectTreeNode> Children
        {
            get;
        } = new AvaloniaList<ProjectTreeNode>();

        public bool IsMissing
        {
            get => _isRepository && !Directory.Exists(_fullPath);
        }

        /// <summary>
        ///     Working copy status of a repository node. Mirrors the state the repository tab
        ///     already computes, and is filled in by the background scan for repositories that
        ///     are not open. Directory and project nodes never carry a state of their own.
        /// </summary>
        public Models.DirtyState Status
        {
            get => _status;
            set
            {
                if (SetProperty(ref _status, value))
                {
                    OnPropertyChanged(nameof(IsRepositoryDirty));
                    OnPropertyChanged(nameof(HasPendingPullOrPush));
                    OnPropertyChanged(nameof(PendingText));
                }
            }
        }

        /// <summary>Repositories with local changes below this node (itself included).</summary>
        public int DirtyRepositories
        {
            get => _dirtyRepositories;
            set
            {
                if (SetProperty(ref _dirtyRepositories, value))
                {
                    OnPropertyChanged(nameof(HasDirtyChildren));
                    OnPropertyChanged(nameof(DirtyCountText));
                }
            }
        }

        /// <summary>
        ///     Number of changed files reported by the last status query. Only meaningful for repository
        ///     nodes; directory nodes show how many repositories below them are dirty instead.
        /// </summary>
        public int LocalChanges
        {
            get => _localChanges;
            set
            {
                if (SetProperty(ref _localChanges, value))
                    OnPropertyChanged(nameof(LocalChangesText));
            }
        }

        public string LocalChangesText
        {
            get => _localChanges > 0 ? $"{_localChanges} 处改动" : string.Empty;
        }

        public bool IsRepositoryDirty
        {
            get => _isRepository && _status != Models.DirtyState.None;
        }

        /// <summary>True when the repository has commits to push or pull.</summary>
        public bool HasPendingPullOrPush
        {
            get => _isRepository && _status.HasFlag(Models.DirtyState.HasPendingPullOrPush);
        }

        public string PendingText
        {
            get => HasPendingPullOrPush ? "待推拉" : string.Empty;
        }

        public bool HasDirtyChildren
        {
            get => !_isRepository && _dirtyRepositories > 0;
        }

        public string DirtyCountText
        {
            get => _dirtyRepositories > 0 ? $"{_dirtyRepositories} 个仓库有改动" : string.Empty;
        }

        /// <summary>
        ///     Opens the repository in a regular tab. The upstream implementation already
        ///     deduplicates by path, so double-clicking an already opened repository just
        ///     activates its tab instead of creating a second one.
        /// </summary>
        public void Open()
        {
            if (_isRepository && Directory.Exists(_fullPath))
                App.GetLauncher().OpenRepositoryInTab(_fullPath, null);
        }

        /// <summary>
        ///     Reads the repository's visible file list on its first expansion and builds the whole
        ///     file layer from it in one pass.
        ///
        ///     Every directory node must be created together with its children, because Avalonia's
        ///     TreeViewItem decides whether a row is expandable from the collection it was bound to:
        ///     a directory whose children only arrive after the user clicks a not-yet-existing
        ///     expander can never be opened. Eager node building costs plain objects only — git runs
        ///     once per repository and the view still creates rows only for expanded branches.
        /// </summary>
        private async System.Threading.Tasks.Task LoadFileLayerAsync()
        {
            if (!_isRepository || _fileLayerLoaded || _fileLayerLoading)
                return;

            if (!Directory.Exists(_fullPath))
                return;

            _fileLayerLoading = true;
            try
            {
                var index = await Models.RepositoryFileIndex.BuildAsync(_fullPath, System.Threading.CancellationToken.None);
                foreach (var child in index.Children)
                    Children.Add(CreateFileNode(child, this, _fullPath));

                _fileLayerLoaded = true;
            }
            catch (System.Exception e)
            {
                Models.Notification.Send(_fullPath, $"读取文件列表失败: {e.Message}", true);
            }
            finally
            {
                _fileLayerLoading = false;
            }
        }

        private static ProjectTreeNode CreateFileNode(Models.RepositoryFileNode source, ProjectTreeNode parent, string repoPath)
        {
            var node = new ProjectTreeNode
            {
                Name = source.Name,
                FullPath = source.FullPath,
                Parent = parent,
                InFileLayer = true,
                IsFile = !source.IsDirectory,
                RepositoryPath = repoPath,
            };

            foreach (var child in source.Children)
                node.Children.Add(CreateFileNode(child, node, repoPath));

            return node;
        }

        /// <summary>Drops the cached file layer and rebuilds it (used by the context menu).</summary>
        public async System.Threading.Tasks.Task ReloadFileLayerAsync()
        {
            if (!_isRepository)
                return;

            _fileLayerLoaded = false;
            Children.Clear();
            await LoadFileLayerAsync();
        }

        private string _name = string.Empty;
        private string _fullPath = string.Empty;
        private bool _isRepository = false;
        private bool _isFile = false;
        private bool _isExpanded = false;
        private bool _fileLayerLoaded = false;
        private bool _fileLayerLoading = false;
        private Models.DirtyState _status = Models.DirtyState.None;
        private int _dirtyRepositories = 0;
        private int _localChanges = 0;
    }
}
