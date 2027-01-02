using System.Text;

namespace SourceGit.Tests
{
    internal sealed class GitTestEnvironment : IDisposable
    {
        internal const ulong Timestamp = 1700000000;
        internal const string UserName = "Fixture User";
        internal const string UserEmail = "fixture@example.invalid";

        public GitTestEnvironment()
        {
            try
            {
                // Git and the command runner inherit the test process environment.
                // Keep repository discovery, configuration, editors and transports local.
                var inheritedNames = Environment.GetEnvironmentVariables().Keys.Cast<string>()
                    .Where(name => name.StartsWith("GIT_", StringComparison.OrdinalIgnoreCase)).ToArray();
                foreach (var name in inheritedNames)
                    Set(name, null);

                foreach (var name in new[]
                {
                    "SSH_ASKPASS", "SSH_ASKPASS_REQUIRE", "SOURCEGIT_LAUNCH_AS_ASKPASS",
                    "LANG", "LC_ALL", "DISPLAY",
                })
                    Set(name, null);

                var hooks = System.IO.Path.Combine(_directory.Path, "empty-hooks");
                Directory.CreateDirectory(hooks);
                var empty = System.IO.Path.Combine(_directory.Path, "empty-config");
                File.WriteAllText(empty, string.Empty);
                var config = System.IO.Path.Combine(_directory.Path, "gitconfig");
                var quotedHooks = hooks.Replace('\\', '/').Replace("\"", "\\\"");
                var quotedEmpty = empty.Replace('\\', '/').Replace("\"", "\\\"");
                File.WriteAllText(config, $"""
                    [user]
                        name = {UserName}
                        email = {UserEmail}
                    [init]
                        defaultBranch = main
                        defaultObjectFormat = sha1
                        templateDir = "{quotedHooks}"
                    [core]
                        hooksPath = "{quotedHooks}"
                        attributesFile = "{quotedEmpty}"
                        excludesFile = "{quotedEmpty}"
                        autocrlf = false
                        safecrlf = false
                        fsmonitor = false
                        editor = true
                    [sequence]
                        editor = true
                    [commit]
                        gpgsign = false
                    [tag]
                        gpgsign = false
                    [credential]
                        helper =
                    [protocol]
                        allow = never
                    [protocol "file"]
                        allow = always
                    [gc]
                        auto = 0
                    [advice]
                        detachedHead = false
                    """, new UTF8Encoding(false));

                Set("GIT_CONFIG_GLOBAL", config);
                Set("GIT_CONFIG_SYSTEM", empty);
                Set("GIT_CONFIG_NOSYSTEM", "1");
                Set("GIT_ATTR_NOSYSTEM", "1");
                Set("GIT_ALLOW_PROTOCOL", "file");
                Set("GIT_TERMINAL_PROMPT", "0");
                Set("GIT_AUTHOR_NAME", UserName);
                Set("GIT_AUTHOR_EMAIL", UserEmail);
                Set("GIT_COMMITTER_NAME", UserName);
                Set("GIT_COMMITTER_EMAIL", UserEmail);
                Set("GIT_AUTHOR_DATE", $"@{Timestamp} +0000");
                Set("GIT_COMMITTER_DATE", $"@{Timestamp} +0000");

                var git = Native.OS.FindGitExecutable();
                if (string.IsNullOrEmpty(git) || !File.Exists(git))
                    throw new InvalidOperationException("The local Git integration tests require a Git executable on PATH.");

                Native.OS.CredentialHelper = string.Empty;
                Native.OS.GitExecutable = git;
            }
            catch
            {
                Dispose();
                throw;
            }
        }

        public void Dispose()
        {
            if (_disposed)
                return;

            _disposed = true;
            Native.OS.GitExecutable = _previousGitExecutable;
            Native.OS.CredentialHelper = _previousCredentialHelper;
            foreach (var (name, value) in _previousEnvironment)
                Environment.SetEnvironmentVariable(name, value);
            _directory.Dispose();
        }

        private void Set(string name, string? value)
        {
            if (!_previousEnvironment.ContainsKey(name))
                _previousEnvironment[name] = Environment.GetEnvironmentVariable(name);
            Environment.SetEnvironmentVariable(name, value);
        }

        private readonly TestDirectory _directory = new("git-environment");
        private readonly string _previousGitExecutable = Native.OS.GitExecutable;
        private readonly string _previousCredentialHelper = Native.OS.CredentialHelper;
        private readonly Dictionary<string, string?> _previousEnvironment = new(
            OperatingSystem.IsWindows() ? StringComparer.OrdinalIgnoreCase : StringComparer.Ordinal);
        private bool _disposed;
    }
}
