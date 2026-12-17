using System;
using System.Collections.Generic;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    /// <summary>
    ///     Git commands used by the AGit-flow workflow of Forgejo (and Gitea).
    ///     See https://forgejo.org/docs/latest/user/git-cli/agit-support/
    /// </summary>
    public partial class AGit : Command
    {
        [GeneratedRegex(@"refs/pull/(\d+)/head")]
        private static partial Regex REG_PULL_REQUEST_REF();

        [GeneratedRegex(@"/-/merge_requests/(\d+)")]
        private static partial Regex REG_GITLAB_MERGE_REQUEST_URL();

        public AGit(string repo, Models.Remote remote)
        {
            WorkingDirectory = repo;
            Context = repo;
            SSHKey = remote.PrivateSSHKey;
            _remote = remote.Name;
        }

        /// <summary>
        ///     Creates (or updates) a pull request:
        ///     `git push [-o topic=...] [-o title=...] [-o description=...] [-o force-push=true] remote local:refs/for/target[/topic]`
        /// </summary>
        /// <returns>Number of the pull request reported by the server, `-1` if the push failed, `0` if the number is unknown.</returns>
        public async Task<int> PushForReviewAsync(string localRef, Models.AGitRefType type, string target, string topic, bool topicAsOption, string title, string description, bool forcePush)
        {
            var builder = new StringBuilder(1024);
            builder.Append("push --progress --verbose");

            if (topicAsOption && !string.IsNullOrEmpty(topic))
                builder.Append(" -o ").Append(QuoteArgument($"topic={topic}"));

            if (!string.IsNullOrWhiteSpace(title))
                builder.Append(" -o ").Append(QuoteArgument($"title={EncodePushOptionValue(title)}"));

            if (!string.IsNullOrWhiteSpace(description))
                builder.Append(" -o ").Append(QuoteArgument($"description={EncodePushOptionValue(description)}"));

            if (forcePush)
                builder.Append(" -o force-push=true");

            builder
                .Append(' ').Append(_remote)
                .Append(' ').Append(localRef).Append(':').Append(Models.AGit.GetRefPrefix(type)).Append(target);

            if (!topicAsOption && !string.IsNullOrEmpty(topic))
                builder.Append('/').Append(topic);

            Args = builder.ToString();

            // Watch the output for the `refs/pull/<N>/head` ref that the server reports back.
            var capture = new PullRequestRefCapture(Log);
            Log = capture;

            var succ = await ExecAsync().ConfigureAwait(false);
            Log = capture.Inner;
            if (!succ)
                return -1;

            return capture.Number;
        }

        /// <summary>
        ///     Pushes a local branch to the head of a pull request: `git push [--force] remote refs/heads/local:refs/pull/N/head`.
        ///     `--force-with-lease` can not be used here, since there's no remote-tracking ref for the pull request.
        /// </summary>
        public async Task<bool> PushToPullRequestAsync(string localBranch, int number, bool force)
        {
            var builder = new StringBuilder(512);
            builder.Append("push --progress --verbose ");
            if (force)
                builder.Append("--force ");

            builder
                .Append(_remote)
                .Append(" refs/heads/").Append(localBranch)
                .Append(':').Append(Models.AGit.GetPullRequestRef(number));

            Args = builder.ToString();
            return await ExecAsync().ConfigureAwait(false);
        }

        /// <summary>
        ///     Creates a merge request on GitLab using Git push options:
        ///     `git push [-u] [--force-with-lease] -o merge_request.create -o merge_request.target=... ... remote local:refs/heads/remoteBranch`
        /// </summary>
        /// <returns>IID of the merge request reported by the server, `-1` if the push failed, `0` if the IID is unknown.</returns>
        public async Task<int> PushGitLabMergeRequestAsync(
            string localRef,
            string remoteBranch,
            string target,
            string title,
            string description,
            bool draft,
            bool removeSourceBranch,
            bool autoMerge,
            bool forcePush,
            bool trackUpstream)
        {
            var builder = new StringBuilder(1024);
            builder.Append("push --progress --verbose");

            if (trackUpstream && localRef.StartsWith("refs/heads/", StringComparison.Ordinal))
                builder.Append(" -u");

            if (forcePush)
                builder.Append(" --force-with-lease");

            builder.Append(" -o merge_request.create");
            builder.Append(" -o ").Append(QuoteArgument($"merge_request.target={target}"));

            if (!string.IsNullOrWhiteSpace(title))
                builder.Append(" -o ").Append(QuoteArgument($"merge_request.title={title.ReplaceLineEndings(" ").Trim()}"));

            if (!string.IsNullOrWhiteSpace(description))
            {
                var encodedDescription = description.ReplaceLineEndings("\n").Trim().Replace("\n", "\\n");
                builder.Append(" -o ").Append(QuoteArgument($"merge_request.description={encodedDescription}"));
            }

            if (draft)
                builder.Append(" -o merge_request.draft");

            if (removeSourceBranch)
                builder.Append(" -o merge_request.remove_source_branch");

            if (autoMerge && !draft)
                builder.Append(" -o merge_request.auto_merge");

            builder
                .Append(' ').Append(_remote)
                .Append(' ').Append(localRef).Append(":refs/heads/").Append(remoteBranch);

            Args = builder.ToString();

            var capture = new PullRequestRefCapture(Log, REG_GITLAB_MERGE_REQUEST_URL());
            Log = capture;

            var succ = await ExecAsync().ConfigureAwait(false);
            Log = capture.Inner;
            if (!succ)
                return -1;

            return capture.Number;
        }

        /// <summary>
        ///     Fetches the head of a pull/merge request into a new local branch: `git fetch remote <ref>:refs/heads/local`.
        /// </summary>
        public async Task<bool> FetchPullRequestAsync(int number, string localBranch, Models.AGitProvider provider = Models.AGitProvider.ForgejoGitea)
        {
            Args = $"fetch --progress --verbose {_remote} {Models.AGit.GetPullRequestRef(number, provider)}:refs/heads/{localBranch}";
            return await ExecAsync().ConfigureAwait(false);
        }

        /// <summary>
        ///     Makes a local branch track a pull/merge request, so that `git pull` (and `git push` on Forgejo/Gitea) use it:
        ///     `git config branch.local.merge <ref>` and `git config branch.local.remote remote`.
        /// </summary>
        public async Task<bool> LinkAsync(string localBranch, int number, Models.AGitProvider provider = Models.AGitProvider.ForgejoGitea)
        {
            var config = new Config(WorkingDirectory).Use(Log);
            var succ = await config.SetAsync($"branch.{localBranch}.merge", Models.AGit.GetPullRequestRef(number, provider)).ConfigureAwait(false);
            if (succ)
                succ = await config.SetAsync($"branch.{localBranch}.remote", _remote).ConfigureAwait(false);

            return succ;
        }

        /// <summary>
        ///     Stops tracking the pull request: unsets `branch.local.merge` and `branch.local.remote`.
        ///     It doesn't need the remote, which may have been removed meanwhile.
        /// </summary>
        public static async Task<bool> UnlinkAsync(string repo, string localBranch, Models.ICommandLog log)
        {
            var config = new Config(repo).Use(log);
            var succ = await config.SetAsync($"branch.{localBranch}.merge", null).ConfigureAwait(false);
            if (succ)
                succ = await config.SetAsync($"branch.{localBranch}.remote", null).ConfigureAwait(false);

            return succ;
        }

        /// <summary>
        ///     Whether `push.default` is `upstream`, read from the repository config only (`git config --local`),
        ///     or from the global config only (`git config --global`) when `repo` is null.
        /// </summary>
        public static async Task<bool> IsPushDefaultUpstreamAsync(string repo)
        {
            var scope = string.IsNullOrEmpty(repo) ? "--global" : "--local";
            var value = await new Config(repo).GetAsync($"{scope} push.default").ConfigureAwait(false);
            return value.Equals("upstream", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>
        ///     `git config [--local|--global] push.default upstream`, or unsets it when disabled.
        ///     The repository config is used, or the global config when `repo` is null.
        /// </summary>
        public static async Task<bool> SetPushDefaultUpstreamAsync(string repo, bool enabled, Models.ICommandLog log)
        {
            return await new Config(repo).Use(log).SetAsync("push.default", enabled ? "upstream" : null).ConfigureAwait(false);
        }

        /// <summary>
        ///     Lists the pull/merge requests of the remote: `git ls-remote remote "refs/.../*/head"`. The newest comes first.
        /// </summary>
        public async Task<(List<Models.AGitPullRequest> PullRequests, string Error)> QueryPullRequestsAsync(Models.AGitProvider provider = Models.AGitProvider.ForgejoGitea)
        {
            var pattern = provider == Models.AGitProvider.GitLab ? "refs/merge-requests/*/head" : "refs/pull/*/head";
            Args = $"ls-remote {_remote} \"{pattern}\"";

            var pullRequests = new List<Models.AGitPullRequest>();
            var rs = await ReadToEndAsync().ConfigureAwait(false);
            if (!rs.IsSuccess)
                return (pullRequests, rs.StdErr.Trim());

            var lines = rs.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var parts = line.Split('\t', 2);
                if (parts.Length != 2 || !Models.AGit.TryParsePullRequestRef(parts[1], out var number, out _))
                    continue;

                pullRequests.Add(new Models.AGitPullRequest() { Number = number, Head = parts[0].Trim() });
            }

            pullRequests.Sort((l, r) => r.Number.CompareTo(l.Number));
            return (pullRequests, null);
        }

        /// <summary>
        ///     Quotes an argument, so that it's parsed back exactly as given (Windows command-line rules,
        ///     which are also used by .NET to split arguments on other platforms).
        /// </summary>
        private static string QuoteArgument(string arg)
        {
            var builder = new StringBuilder(arg.Length + 8);
            builder.Append('"');

            var backslashes = 0;
            foreach (var c in arg)
            {
                if (c == '\\')
                {
                    backslashes++;
                    continue;
                }

                if (c == '"')
                    builder.Append('\\', backslashes * 2 + 1);
                else
                    builder.Append('\\', backslashes);

                builder.Append(c);
                backslashes = 0;
            }

            builder.Append('\\', backslashes * 2);
            builder.Append('"');
            return builder.ToString();
        }

        /// <summary>
        ///     Git doesn't accept push options with line breaks. Forgejo decodes values that start with `{base64}`.
        /// </summary>
        private static string EncodePushOptionValue(string value)
        {
            var normalized = value.ReplaceLineEndings("\n").Trim();
            if (!normalized.Contains('\n'))
                return normalized;

            return $"{{base64}}{Convert.ToBase64String(Encoding.UTF8.GetBytes(normalized))}";
        }

        private class PullRequestRefCapture : Models.ICommandLog
        {
            public Models.ICommandLog Inner { get; }
            public int Number { get; private set; } = 0;

            public PullRequestRefCapture(Models.ICommandLog inner, Regex pattern = null)
            {
                Inner = inner;
                _pattern = pattern ?? REG_PULL_REQUEST_REF();
            }

            public void AppendLine(string line)
            {
                Inner?.AppendLine(line);

                if (string.IsNullOrEmpty(line) || line.StartsWith("$ git ", StringComparison.Ordinal))
                    return;

                var match = _pattern.Match(line);
                if (match.Success && int.TryParse(match.Groups[1].Value, out var number))
                    Number = number;
            }

            private readonly Regex _pattern;
        }

        private readonly string _remote;
    }
}
