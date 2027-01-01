using System;
using System.Text.Json.Serialization;
using CommunityToolkit.Mvvm.ComponentModel;

namespace SourceGit.Models
{
    public enum FilterType
    {
        LocalBranch = 0,
        LocalBranchFolder,
        RemoteBranch,
        RemoteBranchFolder,
        Tag,
    }

    public enum FilterMode
    {
        None = 0,
        Included,
        Excluded,
    }

    public class HistoryFilter : ObservableObject
    {
        public string Pattern
        {
            get => _pattern;
            set => SetProperty(ref _pattern, value);
        }

        public FilterType Type
        {
            get;
            set;
        } = FilterType.LocalBranch;

        public FilterMode Mode
        {
            get => _mode;
            set => SetProperty(ref _mode, value);
        }

        [JsonIgnore]
        public bool IsValid
        {
            get => _isValid;
            set => SetProperty(ref _isValid, value);
        }

        public HistoryFilter()
        {
        }

        public HistoryFilter(string pattern, FilterType type, FilterMode mode)
        {
            _pattern = pattern;
            _mode = mode;
            Type = type;
        }

        public bool MatchesBranch(string fullName)
        {
            return Type switch
            {
                FilterType.LocalBranch or FilterType.RemoteBranch =>
                    fullName.Equals(Pattern, StringComparison.Ordinal),
                FilterType.LocalBranchFolder or FilterType.RemoteBranchFolder =>
                    fullName.StartsWith(Pattern + "/", StringComparison.Ordinal),
                _ => false,
            };
        }

        private string _pattern = string.Empty;
        private FilterMode _mode = FilterMode.None;
        private bool _isValid = true;
    }
}
