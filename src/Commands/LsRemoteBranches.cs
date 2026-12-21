using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    // Lists the branches that currently exist on a remote. It goes through ExecAsync rather than
    // ReadToEndAsync because only the former kills the git process on cancel.
    public class LsRemoteBranches : Command
    {
        private class Collector : Models.ICommandLog
        {
            public readonly List<string> Names = [];

            public void AppendLine(string line)
            {
                if (string.IsNullOrEmpty(line))
                    return;

                var idx = line.IndexOf('\t');
                if (idx <= 0)
                    return;

                var refName = line.Substring(idx + 1).Trim();
                if (refName.StartsWith(PREFIX, StringComparison.Ordinal))
                    Names.Add(refName.Substring(PREFIX.Length));
            }
        }

        private const string PREFIX = "refs/heads/";

        public bool IsReachable
        {
            get;
            private set;
        } = false;

        public LsRemoteBranches(string repo, Models.Remote remote)
        {
            WorkingDirectory = repo;
            Context = repo;
            SSHKey = remote.PrivateSSHKey;
            RaiseError = false;
            Args = $"ls-remote --heads {remote.Name.Quoted()}";
        }

        public async Task<List<string>> GetResultAsync(CancellationToken token)
        {
            var collector = new Collector();
            Log = collector;
            CancellationToken = token;

            // A cancelled git process exits non-zero, yet ExecAsync reports that as success, so the
            // token has to be checked again here.
            IsReachable = await ExecAsync().ConfigureAwait(false) && !token.IsCancellationRequested;
            return IsReachable ? collector.Names : [];
        }
    }
}
