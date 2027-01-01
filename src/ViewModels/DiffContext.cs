using System;
using System.IO;
using System.Threading.Tasks;
using Avalonia.Threading;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    public class DiffContext : ObservableObject
    {
        public string Title
        {
            get;
        }

        public int OldMode
        {
            get => _oldMode;
            private set => SetProperty(ref _oldMode, value);
        }

        public int NewMode
        {
            get => _newMode;
            private set => SetProperty(ref _newMode, value);
        }

        public bool IsTextDiff
        {
            get => _isTextDiff;
            private set => SetProperty(ref _isTextDiff, value);
        }

        public bool IsIgnoreWhitespaceVisible
        {
            get => _isIgnoreWhitespaceVisible;
            private set => SetProperty(ref _isIgnoreWhitespaceVisible, value);
        }

        public object Content
        {
            get => _content;
            private set => SetProperty(ref _content, value);
        }

        public int UnifiedLines
        {
            get => _unifiedLines;
            private set => SetProperty(ref _unifiedLines, value);
        }

        public DiffContext(string repo, Models.DiffOption option, DiffContext previous = null)
        {
            _repo = repo;
            _option = option;

            _unifiedLines = previous?._unifiedLines ?? 4;
            // A different file or revision must not expose the previous diff under its new title.
            if (previous?._info != null && previous._option.ToString() == option.ToString())
            {
                _isTextDiff = previous._isTextDiff;
                _isIgnoreWhitespaceVisible = previous._isIgnoreWhitespaceVisible;
                _content = previous._content;
                _oldMode = previous._oldMode;
                _newMode = previous._newMode;
                _info = previous._info;
            }

            if (string.IsNullOrEmpty(_option.OrgPath) || _option.OrgPath == "/dev/null")
                Title = _option.Path;
            else
                Title = $"{_option.OrgPath} → {_option.Path}";

            LoadContent();
        }

        public void IncrUnified()
        {
            UnifiedLines = _unifiedLines + 1;
            LoadContent();
        }

        public void DecrUnified()
        {
            UnifiedLines = Math.Max(4, _unifiedLines - 1);
            LoadContent();
        }

        public void OpenExternalMergeTool()
        {
            new Commands.DiffTool(_repo, _option).Open();
        }

        public void CheckSettings()
        {
            // A toggle can return to the displayed settings while another load is pending.
            if (Content is null or TextDiffContext or Models.NoOrEOLChange && _requestedSettings != GetSettings())
                LoadContent();

            if (Content is TextDiffContext ctx && !ctx.Data.IsNewOrDeletedFile &&
                ctx.IsSideBySide() != Preferences.Instance.UseSideBySideDiff)
                Content = ctx.SwitchMode();
        }

        private Settings GetSettings()
        {
            var pref = Preferences.Instance;
            return new(pref.UseFullTextDiff ? _entireFileLines : _unifiedLines,
                pref.IgnoreWhitespaceChangesInDiff, pref.IgnoreCRAtEOLInDiff);
        }

        private void LoadContent()
        {
            if (_option.Path.EndsWith('/'))
            {
                OldMode = 0;
                NewMode = 160000;
                IsTextDiff = false;
                IsIgnoreWhitespaceVisible = false;
                Content = null;
                _info = null;
                return;
            }

            var loadId = ++_loadId;
            var previous = _info;
            var settings = GetSettings();
            _requestedSettings = settings;
            Task.Run(async () =>
            {
                var latest = await new Commands.Diff(_repo, _option, settings.Lines, settings.IgnoreWhitespace, settings.IgnoreCRAtEOL)
                    .ReadAsync()
                    .ConfigureAwait(false);

                var info = new Info(settings, latest.OldHash, latest.NewHash, latest.OldMode, latest.NewMode);
                if (info == previous)
                    return;

                object rs = null;
                if (latest.TextDiff is { } textDiff)
                {
                    rs = textDiff;
                }
                else if (latest.LFSDiff is { } lfs)
                {
                    var imgDecoder = ImageSource.GetDecoder(_option.Path);
                    if (imgDecoder != Models.ImageDecoder.None)
                        rs = new LFSImageDiff(_repo, lfs, imgDecoder);
                    else
                        rs = lfs;
                }
                else if (latest.IsBinary)
                {
                    var imgDecoder = ImageSource.GetDecoder(_option.Path);
                    if (imgDecoder != Models.ImageDecoder.None)
                        rs = await CreateImageDiffAsync(imgDecoder).ConfigureAwait(false);
                    else
                        rs = await CreateBinaryDiffAsync().ConfigureAwait(false);
                }
                else if (latest.IsSubmoduleChange)
                {
                    rs = await CreateSubmoduleDiffAsync(latest.OldHash, latest.NewHash).ConfigureAwait(false);
                }
                else if (IsEmptyFileHash(latest.OldHash) || IsEmptyFileHash(latest.NewHash))
                {
                    rs = new Models.EmptyFile();
                }
                else
                {
                    rs = new Models.NoOrEOLChange();
                }

                Dispatcher.UIThread.Post(() =>
                {
                    // A newer request may reuse the displayed diff without posting a result.
                    if (loadId != _loadId)
                        return;

                    _info = info;
                    OldMode = latest.OldMode;
                    NewMode = latest.NewMode;

                    if (rs is Models.TextDiff cur)
                    {
                        IsTextDiff = true;
                        IsIgnoreWhitespaceVisible = true;

                        if (Preferences.Instance.UseSideBySideDiff && !cur.IsNewOrDeletedFile)
                            Content = new TwoSideTextDiff(_option, cur, _content as TextDiffContext);
                        else
                            Content = new CombinedTextDiff(_option, cur, _content as TextDiffContext);
                    }
                    else
                    {
                        IsTextDiff = false;
                        IsIgnoreWhitespaceVisible = (rs is Models.NoOrEOLChange);
                        Content = rs;
                    }
                });
            });
        }

        private async Task<Models.ImageDiff> CreateImageDiffAsync(Models.ImageDecoder imgDecoder)
        {
            var oldPath = string.IsNullOrEmpty(_option.OrgPath) ? _option.Path : _option.OrgPath;
            var imgDiff = new Models.ImageDiff();
            var fullPath = Path.Combine(_repo, _option.Path);

            if (_option.Revisions.Count == 2) // Two revisions are specified, compare them
            {
                if (_option.Revisions[0].Equals("-R", StringComparison.Ordinal)) // `-R` means the old side is the working tree
                {
                    var oldImage = await ImageSource.FromFileAsync(fullPath, imgDecoder).ConfigureAwait(false);
                    imgDiff.Old = oldImage.Bitmap;
                    imgDiff.OldFileSize = oldImage.Size;
                }
                else
                {
                    var oldImage = await ImageSource.FromRevisionAsync(_repo, _option.Revisions[0], oldPath, imgDecoder).ConfigureAwait(false);
                    imgDiff.Old = oldImage.Bitmap;
                    imgDiff.OldFileSize = oldImage.Size;
                }

                if (string.IsNullOrEmpty(_option.Revisions[1])) // Empty string in the second revision means the new side is the working tree
                {
                    var newImage = await ImageSource.FromFileAsync(fullPath, imgDecoder).ConfigureAwait(false);
                    imgDiff.New = newImage.Bitmap;
                    imgDiff.NewFileSize = newImage.Size;
                }
                else
                {
                    var newImage = await ImageSource.FromRevisionAsync(_repo, _option.Revisions[1], _option.Path, imgDecoder).ConfigureAwait(false);
                    imgDiff.New = newImage.Bitmap;
                    imgDiff.NewFileSize = newImage.Size;
                }
            }
            else if (_option.IsUnstaged) // Unstaged change compared to staged or HEAD
            {
                if (!oldPath.Equals("/dev/null", StringComparison.Ordinal))
                {
                    var oldImage = await ImageSource.FromRevisionAsync(_repo, string.Empty, oldPath, imgDecoder).ConfigureAwait(false);
                    imgDiff.Old = oldImage.Bitmap;
                    imgDiff.OldFileSize = oldImage.Size;
                }

                var newImage = await ImageSource.FromFileAsync(fullPath, imgDecoder).ConfigureAwait(false);
                imgDiff.New = newImage.Bitmap;
                imgDiff.NewFileSize = newImage.Size;
            }
            else // Staged change compared to the last commit (HEAD)
            {
                var oldImage = await ImageSource.FromRevisionAsync(_repo, "HEAD", oldPath, imgDecoder).ConfigureAwait(false);
                imgDiff.Old = oldImage.Bitmap;
                imgDiff.OldFileSize = oldImage.Size;

                var newImage = await ImageSource.FromRevisionAsync(_repo, string.Empty, _option.Path, imgDecoder).ConfigureAwait(false);
                imgDiff.New = newImage.Bitmap;
                imgDiff.NewFileSize = newImage.Size;
            }

            return imgDiff;
        }

        private async Task<Models.BinaryDiff> CreateBinaryDiffAsync()
        {
            var oldPath = string.IsNullOrEmpty(_option.OrgPath) ? _option.Path : _option.OrgPath;
            var binaryDiff = new Models.BinaryDiff();
            var fullPath = Path.Combine(_repo, _option.Path);

            binaryDiff.Repository = _repo;
            binaryDiff.FilePath = _option.Path;

            if (_option.Revisions.Count == 2) // Two revisions are specified, compare them
            {
                if (_option.Revisions[0].Equals("-R", StringComparison.Ordinal)) // `-R` means the old side is the working tree
                    binaryDiff.OldSize = File.Exists(fullPath) ? new FileInfo(fullPath).Length : 0;
                else
                    binaryDiff.OldSize = await new Commands.QueryFileSize(_repo, oldPath, _option.Revisions[0]).GetResultAsync().ConfigureAwait(false);

                if (string.IsNullOrEmpty(_option.Revisions[1])) // Empty string in the second revision means the new side is the working tree
                {
                    binaryDiff.NewSize = File.Exists(fullPath) ? new FileInfo(fullPath).Length : 0;
                    binaryDiff.NewRevision = null;
                }
                else
                {
                    binaryDiff.NewSize = await new Commands.QueryFileSize(_repo, _option.Path, _option.Revisions[1]).GetResultAsync().ConfigureAwait(false);
                    binaryDiff.NewRevision = _option.Revisions[1];
                }
            }
            else if (_option.IsUnstaged) // Unstaged change compared to staged or HEAD
            {
                if (!oldPath.Equals("/dev/null", StringComparison.Ordinal))
                    binaryDiff.OldSize = await new Commands.QueryFileSize(_repo, oldPath, string.Empty).GetResultAsync().ConfigureAwait(false);

                binaryDiff.NewSize = File.Exists(fullPath) ? new FileInfo(fullPath).Length : 0;
                binaryDiff.NewRevision = null;
            }
            else // Staged change compared to the last commit (HEAD)
            {
                binaryDiff.OldSize = await new Commands.QueryFileSize(_repo, oldPath, "HEAD").GetResultAsync().ConfigureAwait(false);
                binaryDiff.NewSize = await new Commands.QueryFileSize(_repo, _option.Path, string.Empty).GetResultAsync().ConfigureAwait(false);
                binaryDiff.NewRevision = string.Empty;
            }

            return binaryDiff;
        }

        private async Task<Models.SubmoduleDiff> CreateSubmoduleDiffAsync(string oldRevision, string newRevision)
        {
            var submoduleDiff = new Models.SubmoduleDiff();
            var submoduleRoot = $"{_repo}/{_option.Path}".Replace('\\', '/').TrimEnd('/');
            submoduleDiff.FullPath = submoduleRoot;

            if (IsValidSubmoduleHash(oldRevision))
                submoduleDiff.Old = await new Commands.QuerySubmoduleRevision(submoduleRoot, oldRevision)
                    .GetResultAsync()
                    .ConfigureAwait(false);

            if (IsValidSubmoduleHash(newRevision))
                submoduleDiff.New = await new Commands.QuerySubmoduleRevision(submoduleRoot, newRevision)
                    .GetResultAsync()
                    .ConfigureAwait(false);

            return submoduleDiff;
        }

        private bool IsValidSubmoduleHash(string hash)
        {
            for (int i = 0; i < hash.Length; i++)
            {
                if (hash[i] != '0')
                    return true;
            }

            return false;
        }

        private bool IsEmptyFileHash(string hash)
        {
            if (string.IsNullOrEmpty(hash))
                return false;

            if (hash.Length == 40)
                return hash.Equals(Models.EmptyFile.SHA1, StringComparison.Ordinal);

            if (hash.Length == 64)
                return hash.Equals(Models.EmptyFile.SHA256, StringComparison.Ordinal);

            return false;
        }

        private readonly record struct Settings(int Lines, bool IgnoreWhitespace, bool IgnoreCRAtEOL);
        private record Info(Settings Settings, string OldHash, string NewHash, int OldMode, int NewMode);

        private readonly int _entireFileLines = 999999999;
        private readonly string _repo;
        private readonly Models.DiffOption _option = null;
        private int _oldMode = 0;
        private int _newMode = 0;
        private int _unifiedLines;
        private bool _isTextDiff = false;
        private bool _isIgnoreWhitespaceVisible = true;
        private object _content = null;
        private int _loadId = 0;
        private Settings _requestedSettings;
        private Info _info = null;
    }
}
