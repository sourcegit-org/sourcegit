using System;
using System.Threading;
using System.Threading.Tasks;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.ViewModels
{
    public class SelfUpdate : ObservableObject
    {
        public object Data
        {
            get => _data;
            set => SetProperty(ref _data, value);
        }

        public bool CanAutoUpdate
        {
            get;
        } = Models.SelfUpdater.IsSupported;

        public bool IsUpdating
        {
            get => _isUpdating;
            private set => SetProperty(ref _isUpdating, value);
        }

        public bool IsInstalling
        {
            get => _isInstalling;
            private set => SetProperty(ref _isInstalling, value);
        }

        public double Progress
        {
            get => _progress;
            private set => SetProperty(ref _progress, value);
        }

        public string ErrorMessage
        {
            get => _errorMessage;
            private set => SetProperty(ref _errorMessage, value);
        }

        /// <summary>
        ///     Downloads and installs the new version.
        /// </summary>
        /// <returns>The executable file to restart with, or null if failed/cancelled.</returns>
        public async Task<string> AutoUpdateAsync()
        {
            if (_isUpdating || _data is not Models.Version ver)
                return null;

            ErrorMessage = null;
            Progress = 0;
            IsUpdating = true;

            using var cancellation = new CancellationTokenSource();
            _cancellation = cancellation;

            var token = cancellation.Token;
            var updater = new Models.SelfUpdater();
            var progress = new Progress<double>(v => Progress = v);

            try
            {
                await Task.Run(() => updater.DownloadAsync(ver.TagName, progress, token), token);
                token.ThrowIfCancellationRequested();

                IsInstalling = true;
                return await Task.Run(updater.Install);
            }
            catch (Exception e)
            {
                if (!token.IsCancellationRequested)
                    ErrorMessage = e.Message;

                return null;
            }
            finally
            {
                _cancellation = null;
                await Task.Run(updater.Cleanup);
                IsInstalling = false;
                IsUpdating = false;
            }
        }

        public void Cancel()
        {
            _cancellation?.Cancel();
        }

        private object _data = null;
        private bool _isUpdating = false;
        private bool _isInstalling = false;
        private double _progress = 0;
        private string _errorMessage = null;
        private CancellationTokenSource _cancellation = null;
    }
}
