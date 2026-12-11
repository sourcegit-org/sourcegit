using System;
using System.Collections.Generic;
using System.Text.RegularExpressions;

namespace SourceGit.Models
{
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
    ///     A local branch that tracks the head of a pull request, which means `branch.<name>.merge` is `refs/pull/<N>/head`.
    /// </summary>
    public class AGitLink
    {
        public string Remote { get; set; } = string.Empty;
        public int Number { get; set; } = 0;
        public string Ref => AGit.GetPullRequestRef(Number);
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

        public static string GetPullRequestRef(int number)
        {
            return $"refs/pull/{number}/head";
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
            number = 0;
            if (string.IsNullOrEmpty(refName))
                return false;

            var match = REG_PULL_REQUEST_HEAD().Match(refName.Trim());
            return match.Success && int.TryParse(match.Groups[1].Value, out number) && number > 0;
        }

        /// <summary>
        ///     Finds the local branches that track a pull request, as set up by the Forgejo AGit documentation:
        ///     `branch.<name>.merge = refs/pull/<N>/head` and `branch.<name>.remote = <remote>`.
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

                if (!TryParsePullRequestRef(value, out var number))
                    continue;

                var branch = key.Substring(prefix.Length, key.Length - prefix.Length - suffix.Length);
                if (!config.TryGetValue($"{prefix}{branch}.remote", out var remote) || string.IsNullOrWhiteSpace(remote))
                    continue;

                links[branch] = new AGitLink() { Remote = remote.Trim(), Number = number };
            }

            return links;
        }
    }
}
