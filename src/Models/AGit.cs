using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SourceGit.Models
{
    /// <summary>
    ///     Supported Git hosting providers for push-based PR/MR workflows.
    /// </summary>
    public enum AGitProvider
    {
        ForgejoGitea = 0,
        GitLab,
    }

    /// <summary>
    ///     Ref namespaces of the AGit-flow push interface: `git push <remote> <local>:refs/<type>/<target>[/<topic>]`.
    /// </summary>
    public enum AGitRefType
    {
        For = 0,
        Draft,
        ForReview,
    }

    /// <summary>
    ///     A local branch that tracks the head of a pull/merge request:
    ///     `branch.<name>.merge` is `refs/pull/<N>/head` (Forgejo/Gitea) or `refs/merge-requests/<N>/head` (GitLab).
    /// </summary>
    public class AGitLink
    {
        public string Remote { get; set; } = string.Empty;
        public int Number { get; set; } = 0;
        public AGitProvider Provider { get; set; } = AGitProvider.ForgejoGitea;
        public string Ref => AGit.GetPullRequestRef(Number, Provider);
        public bool CanPushDirectly => Provider == AGitProvider.ForgejoGitea;
    }

    /// <summary>
    ///     A pull request read from the `refs/pull/<N>/head` refs advertised by a remote.
    /// </summary>
    public class AGitPullRequest
    {
        public int Number { get; set; } = 0;
        public string Head { get; set; } = string.Empty;
    }

    public static partial class AGit
    {
        [GeneratedRegex(@"^refs/pull/(\d+)/head$")]
        private static partial Regex REG_PULL_REQUEST_HEAD();

        [GeneratedRegex(@"^refs/merge-requests/(\d+)/head$")]
        private static partial Regex REG_MERGE_REQUEST_HEAD();

        public static string GetPullRequestRef(int number, AGitProvider provider = AGitProvider.ForgejoGitea)
        {
            return provider == AGitProvider.GitLab
                ? $"refs/merge-requests/{number}/head"
                : $"refs/pull/{number}/head";
        }

        public static string GetPullRequestWebURL(string visitURL, int number, AGitProvider provider)
        {
            return provider == AGitProvider.GitLab
                ? $"{visitURL}/-/merge_requests/{number}"
                : $"{visitURL}/pulls/{number}";
        }

        public static AGitProvider DetectProvider(Remote remote)
        {
            if (remote != null &&
                remote.TryGetVisitURL(out var url) &&
                Uri.TryCreate(url, UriKind.Absolute, out var uri) &&
                uri.Host.Contains("gitlab", StringComparison.OrdinalIgnoreCase))
            {
                return AGitProvider.GitLab;
            }

            return AGitProvider.ForgejoGitea;
        }

        public static string GetRefPrefix(AGitRefType type)
        {
            return type switch
            {
                AGitRefType.Draft => "refs/draft/",
                AGitRefType.ForReview => "refs/for-review/",
                _ => "refs/for/",
            };
        }

        public static bool TryParsePullRequestRef(string refName, out int number)
        {
            return TryParsePullRequestRef(refName, out number, out _);
        }

        public static bool TryParsePullRequestRef(string refName, out int number, out AGitProvider provider)
        {
            number = 0;
            provider = AGitProvider.ForgejoGitea;
            if (string.IsNullOrEmpty(refName))
                return false;

            var trimmed = refName.Trim();
            var match = REG_PULL_REQUEST_HEAD().Match(trimmed);
            if (match.Success && int.TryParse(match.Groups[1].Value, out number) && number > 0)
            {
                provider = AGitProvider.ForgejoGitea;
                return true;
            }

            match = REG_MERGE_REQUEST_HEAD().Match(trimmed);
            if (match.Success && int.TryParse(match.Groups[1].Value, out number) && number > 0)
            {
                provider = AGitProvider.GitLab;
                return true;
            }

            return false;
        }

        /// <summary>
        ///     Finds the local branches that track a pull/merge request:
        ///     `branch.<name>.merge = refs/pull/<N>/head` or `refs/merge-requests/<N>/head` and `branch.<name>.remote = <remote>`.
        /// </summary>
        /// <param name="config">Output of `git config -l`, with case-insensitive keys.</param>
        /// <returns>The links, by local branch name.</returns>
        public static Dictionary<string, AGitLink> ParseLinks(Dictionary<string, string> config)
        {
            const string prefix = "branch.";
            const string suffix = ".merge";

            var links = new Dictionary<string, AGitLink>(StringComparer.Ordinal);
            foreach (var (key, value) in config)
            {
                if (key.Length <= prefix.Length + suffix.Length ||
                    !key.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ||
                    !key.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
                    continue;

                if (!TryParsePullRequestRef(value, out var number, out var provider))
                    continue;

                var branch = key.Substring(prefix.Length, key.Length - prefix.Length - suffix.Length);
                if (!config.TryGetValue($"{prefix}{branch}.remote", out var remote) || string.IsNullOrWhiteSpace(remote))
                    continue;

                links[branch] = new AGitLink()
                {
                    Remote = remote.Trim(),
                    Number = number,
                    Provider = provider,
                };
            }

            return links;
        }
    }
}
