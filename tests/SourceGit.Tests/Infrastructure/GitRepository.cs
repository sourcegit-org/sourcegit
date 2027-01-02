using System.Diagnostics;
using System.Text;

using Xunit.Sdk;

namespace SourceGit.Tests
{
    internal sealed class GitRepository : IDisposable
    {
        internal sealed record GitResult(int ExitCode, string StdOut, string StdErr);

        public string Path { get; }
        public string RootPath => System.IO.Path.GetDirectoryName(Path)!;
        public ulong LastCommitTimestamp { get; private set; }

        public GitRepository(bool bare = false)
        {
            Path = System.IO.Path.Combine(_directory.Path, "repo");
            Directory.CreateDirectory(Path);
            try
            {
                var arguments = new List<string> { "init", "--quiet", "--initial-branch=main", "--object-format=sha1" };
                if (bare)
                    arguments.Add("--bare");
                GitAsync(arguments.ToArray()).GetAwaiter().GetResult();
                // Git reports physical paths on systems whose temp directory is a
                // symlink (for example /var on macOS). Keep all fixture oracles aligned.
                Path = System.IO.Path.GetFullPath(GitAsync("rev-parse", bare ? "--absolute-git-dir" : "--show-toplevel")
                    .GetAwaiter().GetResult().Trim());
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public string WriteFile(string relativePath, string content)
        {
            var path = ResolveOwnedPath(Path, relativePath);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content, new UTF8Encoding(false));
            return path;
        }

        public string WriteBytes(string relativePath, byte[] bytes)
        {
            var path = ResolveOwnedPath(Path, relativePath);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, bytes);
            return path;
        }

        public string ReadFile(string relativePath) => File.ReadAllText(ResolveOwnedPath(Path, relativePath));

        public string SiblingPath(string name) => ResolveOwnedPath(RootPath, name);

        public string CreatePathspec(params string[] paths)
        {
            var path = SiblingPath($"pathspec-{Guid.NewGuid():N}.txt");
            File.WriteAllLines(path, paths, new UTF8Encoding(false));
            return path;
        }

        public async Task<string> GitAsync(params string[] arguments)
        {
            var result = await RunAsync(arguments).ConfigureAwait(false);
            RequireSuccess(result, arguments);
            return result.StdOut;
        }

        public Task<GitResult> RunAsync(params string[] arguments) => RunAtAsync(Path, arguments);

        public async Task<string> CommitAsync(string message, string authorName = GitTestEnvironment.UserName,
            string authorEmail = GitTestEnvironment.UserEmail)
        {
            await GitAsync("add", "--all").ConfigureAwait(false);
            LastCommitTimestamp = GitTestEnvironment.Timestamp + ++_commitCount;
            var environment = new Dictionary<string, string>
            {
                ["GIT_AUTHOR_NAME"] = authorName,
                ["GIT_AUTHOR_EMAIL"] = authorEmail,
                ["GIT_AUTHOR_DATE"] = $"@{LastCommitTimestamp} +0000",
                ["GIT_COMMITTER_DATE"] = $"@{LastCommitTimestamp} +0000",
            };
            string[] arguments = ["commit", "--quiet", "--allow-empty", "--no-gpg-sign", "-m", message];
            var result = await RunAtAsync(Path, arguments, environment).ConfigureAwait(false);
            RequireSuccess(result, arguments);
            return await HeadAsync().ConfigureAwait(false);
        }

        public Task<string> HeadAsync() => RevParseAsync("HEAD");

        public async Task<string> RevParseAsync(string revision) =>
            (await GitAsync("rev-parse", revision).ConfigureAwait(false)).Trim();

        public static async Task<GitResult> RunAtAsync(string directory, string[] arguments,
            IReadOnlyDictionary<string, string>? environment = null)
        {
            var info = new ProcessStartInfo(Native.OS.GitExecutable)
            {
                WorkingDirectory = directory,
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                StandardOutputEncoding = Encoding.UTF8,
                StandardErrorEncoding = Encoding.UTF8,
            };
            foreach (var argument in arguments)
                info.ArgumentList.Add(argument);
            info.Environment["LANG"] = "C";
            info.Environment["LC_ALL"] = "C";
            if (environment != null)
            {
                foreach (var (key, value) in environment)
                    info.Environment[key] = value;
            }

            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(30));
            using var process = Process.Start(info) ?? throw new InvalidOperationException("Git could not be started.");
            var output = process.StandardOutput.ReadToEndAsync(timeout.Token);
            var error = process.StandardError.ReadToEndAsync(timeout.Token);
            try
            {
                await process.WaitForExitAsync(timeout.Token).ConfigureAwait(false);
                return new GitResult(process.ExitCode, await output.ConfigureAwait(false), await error.ConfigureAwait(false));
            }
            catch (OperationCanceledException)
            {
                if (!process.HasExited)
                    process.Kill(entireProcessTree: true);
                throw new XunitException($"The local Git fixture timed out: git {string.Join(' ', arguments)}");
            }
        }

        public void Dispose() => _directory.Dispose();

        private static string ResolveOwnedPath(string root, string relativePath)
        {
            var path = System.IO.Path.GetFullPath(System.IO.Path.Combine(root, relativePath));
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            if (!path.Equals(root, comparison) && !path.StartsWith(root + System.IO.Path.DirectorySeparatorChar, comparison))
                throw new ArgumentException("The path must remain inside this disposable Git fixture.", nameof(relativePath));
            return path;
        }

        private static void RequireSuccess(GitResult result, string[] arguments)
        {
            if (result.ExitCode != 0)
                throw new XunitException($"Fixture command failed ({result.ExitCode}): git {string.Join(' ', arguments)}\n{result.StdErr}");
        }

        private readonly TestDirectory _directory = new("git");
        private ulong _commitCount;
    }
}
