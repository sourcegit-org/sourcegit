using System;
using System.Collections.Generic;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    public class FileHistoriesRevisionFile(string path, object content = null, bool canOpenWithDefaultEditor = false)
    {
        public string Path { get; set; } = path;
        public object Content { get; set; } = content;
        public bool CanOpenWithDefaultEditor { get; set; } = canOpenWithDefaultEditor;
    }

    internal static class RevisionFileContent
    {
        internal static async Task<object> LoadAsync(string repo, string revision, Models.Object file)
        {
            if (file == null)
                return null;

            var path = file.Path;
            if (file.Type == Models.ObjectType.Commit)
            {
                var root = Path.Combine(repo, path).Replace('\\', '/').TrimEnd('/');
                return await new Commands.QuerySubmoduleRevision(root, file.SHA).GetResultAsync().ConfigureAwait(false);
            }

            if (file.Type != Models.ObjectType.Blob)
                return null;

            if (await new Commands.IsBinary(repo, revision, path).GetResultAsync().ConfigureAwait(false))
            {
                var decoder = ImageSource.GetDecoder(path);
                if (decoder != Models.ImageDecoder.None)
                {
                    var source = await ImageSource.FromRevisionAsync(repo, revision, path, decoder).ConfigureAwait(false);
                    return new Models.RevisionImageFile(path, source.Bitmap, source.Size);
                }

                var size = await new Commands.QueryFileSize(repo, path, revision).GetResultAsync().ConfigureAwait(false);
                return new Models.RevisionBinaryFile(repo, path, revision, size);
            }

            await using var stream = await Commands.QueryFileContent.RunAsync(repo, revision, path).ConfigureAwait(false);
            var content = await new StreamReader(stream).ReadToEndAsync().ConfigureAwait(false);
            var lfs = Models.LFSObject.Parse(content);
            if (lfs == null)
                return new Models.RevisionTextFile() { FileName = path, Content = content };

            var imgDecoder = ImageSource.GetDecoder(path);
            if (imgDecoder != Models.ImageDecoder.None)
                return new RevisionLFSImage(repo, path, lfs, imgDecoder);

            return new Models.RevisionLFSObject() { Object = lfs };
        }
    }

    public class FileHistoriesSingleRevisionViewMode
    {
        public bool IsDiff
        {
            get;
            set;
        } = true;
    }

    public class FileHistoriesSingleRevision : ObservableObject
    {
        public bool IsDiffMode
        {
            get => _viewMode.IsDiff;
            set
            {
                if (_viewMode.IsDiff != value)
                {
                    _viewMode.IsDiff = value;
                    RefreshViewContent();
                }
            }
        }

        public object ViewContent
        {
            get => _viewContent;
            set => SetProperty(ref _viewContent, value);
        }

        public FileHistoriesSingleRevision(string repo, Models.FileVersion revision, FileHistoriesSingleRevisionViewMode viewMode)
        {
            _repo = repo;
            _revision = revision;
            _viewMode = viewMode;
            RefreshViewContent();
        }

        public void SetRevision(Models.FileVersion revision)
        {
            _revision = revision;
            RefreshViewContent();
        }

        public async Task<bool> ResetToSelectedRevisionAsync()
        {
            return await new Commands.Checkout(_repo)
                .FileWithRevisionAsync(_revision.Path, _revision.SHA)
                .ConfigureAwait(false);
        }

        public async Task OpenWithDefaultEditorAsync()
        {
            if (_viewContent is not FileHistoriesRevisionFile { CanOpenWithDefaultEditor: true })
                return;

            var fullPath = Native.OS.GetAbsPath(_repo, _revision.Path);
            var fileName = Path.GetFileNameWithoutExtension(fullPath) ?? "";
            var fileExt = Path.GetExtension(fullPath) ?? "";
            var tmpFile = Path.Combine(Path.GetTempPath(), $"{fileName}~{_revision.SHA.AsSpan(0, 10)}{fileExt}");

            await Commands.SaveRevisionFile
                .RunAsync(_repo, _revision.SHA, _revision.Path, tmpFile)
                .ConfigureAwait(false);

            Native.OS.OpenWithDefaultEditor(tmpFile);
        }

        private void RefreshViewContent()
        {
            var loadId = ++_loadId;
            if (_viewMode.IsDiff)
            {
                ViewContent = new DiffContext(_repo, new(_revision), _viewContent as DiffContext);
                return;
            }

            var revision = _revision;
            ViewContent = null;
            Task.Run(async () =>
            {
                var objects = await new Commands.QueryRevisionObjects(_repo, revision.SHA, revision.Path)
                    .GetResultAsync()
                    .ConfigureAwait(false);

                var file = objects.Count > 0 ? objects[0] : null;
                var content = await RevisionFileContent.LoadAsync(_repo, revision.SHA, file).ConfigureAwait(false);
                Dispatcher.UIThread.Post(() =>
                {
                    if (loadId == _loadId)
                        ViewContent = new FileHistoriesRevisionFile(revision.Path, content, file?.Type == Models.ObjectType.Blob);
                });
            });
        }

        private string _repo = null;
        private Models.FileVersion _revision = null;
        private FileHistoriesSingleRevisionViewMode _viewMode = null;
        private int _loadId = 0;
        private object _viewContent = null;
    }

    public class FileHistoriesCompareRevisions : ObservableObject
    {
        public Models.FileVersion StartPoint
        {
            get => _startPoint;
            set => SetProperty(ref _startPoint, value);
        }

        public Models.FileVersion EndPoint
        {
            get => _endPoint;
            set => SetProperty(ref _endPoint, value);
        }

        public DiffContext ViewContent
        {
            get => _viewContent;
            set => SetProperty(ref _viewContent, value);
        }

        public FileHistoriesCompareRevisions(string repo, Models.FileVersion start, Models.FileVersion end)
        {
            _repo = repo;
            _startPoint = start;
            _endPoint = end;
            _viewContent = new(_repo, new(start, end));
        }

        public void Swap()
        {
            (StartPoint, EndPoint) = (_endPoint, _startPoint);
            ViewContent = new(_repo, new(_startPoint, _endPoint), _viewContent);
        }

        public Task<bool> SaveAsPatch(string saveTo)
        {
            return Commands.SaveChangesAsPatch.ProcessFileHistoryAsync(_repo, _startPoint, _endPoint, saveTo);
        }

        private string _repo = null;
        private Models.FileVersion _startPoint = null;
        private Models.FileVersion _endPoint = null;
        private DiffContext _viewContent = null;
    }

    public class FileHistories : ObservableObject
    {
        public string Title
        {
            get;
        }

        public bool IsLoading
        {
            get => _isLoading;
            private set => SetProperty(ref _isLoading, value);
        }

        public List<Models.FileVersion> Revisions
        {
            get => _revisions;
            set => SetProperty(ref _revisions, value);
        }

        public List<Models.FileVersion> SelectedRevisions
        {
            get => _selectedRevisions;
            set
            {
                if (SetProperty(ref _selectedRevisions, value))
                    RefreshViewContent();
            }
        }

        public object ViewContent
        {
            get => _viewContent;
            private set => SetProperty(ref _viewContent, value);
        }

        public FileHistories(string repo, string file, string commit = null)
        {
            if (!string.IsNullOrEmpty(commit))
                Title = $"{file} @ {commit}";
            else
                Title = file;

            _repo = repo;

            Task.Run(async () =>
            {
                var revisions = await new Commands.QueryFileHistory(_repo, file, commit)
                    .GetResultAsync()
                    .ConfigureAwait(false);

                Dispatcher.UIThread.Post(() =>
                {
                    IsLoading = false;
                    Revisions = revisions;
                });
            });
        }

        public void NavigateToCommit(Models.FileVersion revision)
        {
            var launcher = App.GetLauncher();
            if (launcher != null)
            {
                foreach (var page in launcher.Pages)
                {
                    if (page.Data is Repository repo && repo.FullPath.Equals(_repo, StringComparison.Ordinal))
                    {
                        repo.NavigateToCommit(revision.SHA);
                        break;
                    }
                }
            }
        }

        public string GetCommitFullMessage(Models.FileVersion revision)
        {
            var sha = revision.SHA;
            if (_fullCommitMessages.TryGetValue(sha, out var msg))
                return msg;

            msg = new Commands.QueryCommitFullMessage(_repo, sha).GetResult();
            _fullCommitMessages[sha] = msg;
            return msg;
        }

        private void RefreshViewContent()
        {
            var count = _selectedRevisions?.Count ?? 0;
            if (count == 0)
            {
                ViewContent = null;
            }
            else if (count == 1)
            {
                if (_viewContent is FileHistoriesSingleRevision single)
                    single.SetRevision(_selectedRevisions[0]);
                else
                    ViewContent = new FileHistoriesSingleRevision(_repo, _selectedRevisions[0], _viewMode);
            }
            else if (count == 2)
            {
                ViewContent = new FileHistoriesCompareRevisions(_repo, _selectedRevisions[0], _selectedRevisions[1]);
            }
            else
            {
                ViewContent = _selectedRevisions.Count;
            }
        }

        private readonly string _repo = null;
        private bool _isLoading = true;
        private FileHistoriesSingleRevisionViewMode _viewMode = new();
        private List<Models.FileVersion> _revisions = null;
        private List<Models.FileVersion> _selectedRevisions = [];
        private Dictionary<string, string> _fullCommitMessages = new();
        private object _viewContent = null;
    }
}
