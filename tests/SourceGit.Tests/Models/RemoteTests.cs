using Xunit;

using SourceGit.Models;

namespace SourceGit.Tests
{
    [Trait("Category", "Unit")]
    public class RemoteTests
    {
        [Theory]
        [InlineData("https://host.example/group/repo", false)]
        [InlineData("http://host.example/group/repo.git", false)]
        [InlineData("git://host.example/group/repo", false)]
        [InlineData("git@host.example:group/repo.git", true)]
        [InlineData("ssh://user@host.example:2222/group/repo.git", true)]
        [InlineData("ssh://host.example/group/repo", true)]
        [InlineData("file:///repo", false)]
        [InlineData("./repo", false)]
        [InlineData("../repo", false)]
        public void IsValidUrl_SupportedForms_RecognizesTransport(string value, bool isSsh)
        {
            Assert.Multiple(
                () => Assert.True(Remote.IsValidURL(value)),
                () => Assert.Equal(isSsh, Remote.IsSSH(value)));
        }

        [Theory]
        [InlineData(null)]
        [InlineData("")]
        [InlineData(" ")]
        [InlineData("https://host.example/")]
        [InlineData("https://host.example/repo.")]
        [InlineData("ftp://host.example/group/repo")]
        public void IsValidUrl_InvalidForms_RejectsInput(string? value)
        {
            Assert.Multiple(
                () => Assert.False(Remote.IsValidURL(value!)),
                () => Assert.False(Remote.IsSSH(value!)));
        }

        [Fact]
        public void IsValidUrl_LocalDirectory_AcceptsOnlyExistingAbsolutePath()
        {
            using var directory = new TestDirectory();

            Assert.Multiple(
                () => Assert.True(Remote.IsValidURL(directory.Path)),
                () => Assert.False(Remote.IsValidURL(Path.Combine(directory.Path, "missing"))));
        }

        [Theory]
        [InlineData("https://user:password@gitlab.example:8443/group/repo.git", "https://gitlab.example:8443/group/repo")]
        [InlineData("https://user:password@github.com:443/org/repo.git", "https://github.com/org/repo")]
        [InlineData("http://user:password@forge.example:80/org/repo.git", "http://forge.example/org/repo")]
        [InlineData("https://forge.example/org/repo?secret=discard#fragment", "https://forge.example/org/repo")]
        public void TryGetVisitUrl_Http_RemovesPrivatePartsAndPreservesNonDefaultPort(string remoteUrl, string expected)
        {
            var remote = new Remote { URL = remoteUrl };

            var result = remote.TryGetVisitURL(out var visitUrl);

            Assert.Multiple(
                () => Assert.True(result),
                () => Assert.Equal(expected, visitUrl));
        }

        [Theory]
        [InlineData("git@github.com:org/repo.git", "github.com", "https://github.com/org/repo")]
        [InlineData("git@ssh.bitbucket.org:org/repo.git", "bitbucket.org", "https://bitbucket.org/org/repo")]
        public void TryGetVisitUrl_Ssh_UsesKnownHttpsAndBitbucketWebHosts(string remoteUrl, string httpsHost, string expected)
        {
            // These built-in host branches seed the cache without starting a network check.
            HTTPSValidator.Add(httpsHost);
            var remote = new Remote { URL = remoteUrl };

            var result = remote.TryGetVisitURL(out var visitUrl);

            Assert.Multiple(
                () => Assert.True(result),
                () => Assert.Equal(expected, visitUrl));
        }

        [Fact]
        public void TryGetVisitUrl_UnsupportedTransport_ReturnsNoLink()
        {
            var remote = new Remote { URL = "file:///repo" };

            var result = remote.TryGetVisitURL(out var url);

            Assert.Multiple(
                () => Assert.False(result),
                () => Assert.Null(url));
        }

        [Fact]
        public void TryGetVisitUrl_UncachedSshHost_UsesHttpWithoutCheckingNetwork()
        {
            var remote = new Remote { URL = "git@sourcegit-uncached-tests.invalid:team/repo.git" };

            var result = remote.TryGetVisitURL(out var url);

            Assert.Multiple(
                () => Assert.True(result),
                () => Assert.Equal("http://sourcegit-uncached-tests.invalid/team/repo", url));
        }

        [Theory]
        [InlineData("github.com", "/compare/feature%2fa+b?expand=1")]
        [InlineData("gitlab.example", "/-/merge_requests/new?merge_request%5Bsource_branch%5D=feature%2fa+b")]
        [InlineData("gitee.com", "/pulls/new?source=feature%2fa+b")]
        [InlineData("bitbucket.org", "/pull-requests/new?source=feature%2fa+b")]
        [InlineData("gitea.org", "/compare/feature%2fa+b")]
        [InlineData("dev.azure.com", "/pullrequestcreate?sourceRef=feature%2fa+b")]
        [InlineData("team.visualstudio.com", "/pullrequestcreate?sourceRef=feature%2fa+b")]
        public void TryGetCreatePullRequestUrl_SupportedHost_EncodesBranchInServiceRoute(string host, string suffix)
        {
            var remote = new Remote { URL = $"https://{host}/org/repo.git" };

            var result = remote.TryGetCreatePullRequestURL(out var url, "feature/a b");

            Assert.Multiple(
                () => Assert.True(result),
                () => Assert.Equal($"https://{host}/org/repo{suffix}", url));
        }

        [Theory]
        [InlineData("https://unknown.example/org/repo")]
        [InlineData("file:///repo")]
        public void TryGetCreatePullRequestUrl_UnsupportedRemote_ReturnsNoLink(string remoteUrl)
        {
            var remote = new Remote { URL = remoteUrl };

            var result = remote.TryGetCreatePullRequestURL(out var url, "topic");

            Assert.Multiple(
                () => Assert.False(result),
                () => Assert.Null(url));
        }

        [Fact]
        public void CommitLinks_MixedHosts_PreservesOrderAndSelectsDistinctCommitRoutes()
        {
            var remotes = new List<Remote>
            {
                new() { URL = "https://github.com/org/one.git" },
                new() { URL = "https://unknown.example/org/ignored.git" },
                new() { URL = "https://gitlab.example/team/two.git" },
                new() { URL = "file:///ignored" },
                new() { URL = "https://bitbucket.org/team/three.git" },
                new() { URL = "https://codeberg.org/team/four.git" },
                new() { URL = "https://git.sr.ht/~team/five" },
            };

            var links = CommitLink.Get(remotes);

            Assert.Equal(new[]
            {
                ("GitHub (org/one)", "https://github.com/org/one/commit/"),
                ("GitLab (team/two)", "https://gitlab.example/team/two/-/commit/"),
                ("BitBucket (team/three)", "https://bitbucket.org/team/three/commits/"),
                ("Codeberg (team/four)", "https://codeberg.org/team/four/commit/"),
                ("sourcehut (~team/five)", "https://git.sr.ht/~team/five/commit/"),
            }, links.Select(link => (link.Name, link.URLPrefix)));
        }
    }
}
