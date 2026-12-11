using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    // [wxd-gaming] 新增：读取远端当前的分支列表，供「分支剪裁」弹窗独立展示，不依赖本地已有的远程跟踪 ref。
    // 这里走 ExecAsync 而不是 ReadToEndAsync：只有前者在取消时会真正杀掉 git 进程，而读远端可能长时间卡在网络上。
    // en: Lists the branches that currently exist on a remote so the prune dialog can show them without
    // relying on the local remote-tracking refs. It goes through ExecAsync rather than ReadToEndAsync
    // because only the former kills the git process on cancel, and a remote read can hang on the network.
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

        // 区分「远端可达但没有分支」和「根本读不到」，调用方不能靠返回的列表是否为空来猜。
        // en: Tells an empty branch list apart from an unreadable remote; callers must not infer it from
        // the result count.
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

            // 被取消时进程非零退出，但 ExecAsync 会把它当成功返回，所以这里再查一次 token。
            // en: A cancelled git process exits non-zero, yet ExecAsync reports that as success, so the
            // token has to be checked again here.
            IsReachable = await ExecAsync().ConfigureAwait(false) && !token.IsCancellationRequested;
            return IsReachable ? collector.Names : [];
        }
    }
}
