using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Net.Http;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading;
using System.Threading.Tasks;

namespace SourceGit.Models
{
    public class ReleaseAsset
    {
        [JsonPropertyName("name")]
        public string Name { get; set; }

        [JsonPropertyName("size")]
        public long Size { get; set; }

        [JsonPropertyName("digest")]
        public string Digest { get; set; }

        [JsonPropertyName("browser_download_url")]
        public string DownloadURL { get; set; }
    }

    public class ReleaseInfo
    {
        [JsonPropertyName("assets")]
        public List<ReleaseAsset> Assets { get; set; } = [];
    }

    /// <summary>
    ///     Downloads a release package and replaces the running copy with it. Supports the Windows zip package and
    ///     Linux AppImage. All other packages are managed by the system or a package manager.
    /// </summary>
    public class SelfUpdater
    {
        public static bool IsSupported => FindTarget() != null;

        /// <summary>
        ///     Downloads and verifies the package. Nothing of the installed copy is touched.
        /// </summary>
        public async Task DownloadAsync(string tag, IProgress<double> progress, CancellationToken token)
        {
            _target = FindTarget() ?? throw new NotSupportedException("This installation can not be updated automatically.");

            // Staging next to the installed copy guarantees that we have write permission and files can be moved (same volume).
            var stagingDir = Path.Combine(Path.GetDirectoryName(_target)!, STAGING_PREFIX + Guid.NewGuid().ToString("N")[..8]);
            Directory.CreateDirectory(stagingDir);
            _stagingDir = stagingDir;

            using var client = new HttpClient();
            client.DefaultRequestHeaders.UserAgent.ParseAdd("SourceGit");

            var json = await client.GetStringAsync($"{RELEASE_API}/{Uri.EscapeDataString(tag)}", token).ConfigureAwait(false);
            var release = JsonSerializer.Deserialize(json, JsonCodeGen.Default.ReleaseInfo);
            var assetName = GetAssetName(tag);
            var asset = release?.Assets?.Find(x => assetName.Equals(x.Name, StringComparison.Ordinal))
                ?? throw new FileNotFoundException($"Package '{assetName}' not found in release '{tag}'.");

            const string digestPrefix = "sha256:";
            if (asset.Digest == null || !asset.Digest.StartsWith(digestPrefix, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException($"Package '{assetName}' has no SHA-256 digest to verify.");

            _package = Path.Combine(stagingDir, "package");

            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            using (var response = await client.GetAsync(asset.DownloadURL, HttpCompletionOption.ResponseHeadersRead, token).ConfigureAwait(false))
            {
                response.EnsureSuccessStatusCode();

                await using var input = await response.Content.ReadAsStreamAsync(token).ConfigureAwait(false);
                await using var output = File.Create(_package);

                var buffer = new byte[81920];
                var received = 0L;
                var lastPercent = 0L;
                int read;
                while ((read = await input.ReadAsync(buffer, token).ConfigureAwait(false)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), token).ConfigureAwait(false);
                    hash.AppendData(buffer, 0, read);
                    received += read;

                    var percent = asset.Size > 0 ? Math.Min(100, received * 100 / asset.Size) : 0;
                    if (percent != lastPercent)
                    {
                        lastPercent = percent;
                        progress?.Report(percent);
                    }
                }
            }

            var actual = Convert.ToHexString(hash.GetHashAndReset());
            if (!actual.Equals(asset.Digest[digestPrefix.Length..], StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SHA-256 of the downloaded package does not match.");
        }

        /// <summary>
        ///     Replaces the installed copy with the downloaded package.
        /// </summary>
        /// <returns>The executable file to start</returns>
        public string Install()
        {
            if (OperatingSystem.IsLinux())
            {
                // The running AppImage keeps using the old inode.
                File.SetUnixFileMode(_package, File.GetUnixFileMode(_target) | UnixFileMode.UserExecute);
                File.Move(_package, _target, true);
                return _target;
            }

            var extractDir = Path.Combine(_stagingDir, "new");
            ZipFile.ExtractToDirectory(_package, extractDir);

            // All files in the zip package are placed in the `SourceGit` folder.
            var sourceDir = Path.Combine(extractDir, "SourceGit");
            if (!File.Exists(Path.Combine(sourceDir, WINDOWS_EXECUTABLE)))
                throw new InvalidDataException($"'{WINDOWS_EXECUTABLE}' not found in the downloaded package.");

            ReplaceFiles(sourceDir, Path.GetDirectoryName(_target)!, Path.Combine(_stagingDir, "old"));
            return _target;
        }

        /// <summary>
        ///     Removes the temporary files of this update.
        /// </summary>
        public void Cleanup()
        {
            if (_stagingDir != null)
                TryDeleteDirectory(_stagingDir);
        }

        /// <summary>
        ///     Removes files left by previous updates (the old executable can not be deleted while it is running).
        /// </summary>
        public static async Task CleanupLeftoversAsync()
        {
            // The old process may still be exiting when this app is restarted by an update.
            await Task.Delay(5000).ConfigureAwait(false);

            try
            {
                if (FindTarget() is not { } target)
                    return;

                foreach (var dir in Directory.GetDirectories(Path.GetDirectoryName(target)!, STAGING_PREFIX + "*"))
                    TryDeleteDirectory(dir);
            }
            catch
            {
                // Ignore exceptions. Try again on next startup.
            }
        }

        private static string FindTarget()
        {
            var exec = Environment.ProcessPath;
            if (string.IsNullOrEmpty(exec))
                return null;

            if (OperatingSystem.IsWindows())
            {
                if (!Path.GetFileName(exec).Equals(WINDOWS_EXECUTABLE, StringComparison.OrdinalIgnoreCase))
                    return null;

                // Leave the copies installed by package managers alone.
                if (exec.Contains(@"\scoop\apps\", StringComparison.OrdinalIgnoreCase) ||
                    exec.Contains(@"\WinGet\Packages\", StringComparison.OrdinalIgnoreCase))
                    return null;

                return exec;
            }

            if (OperatingSystem.IsLinux())
            {
                // These variables are inherited by child processes. Make sure they do not belong to another AppImage
                // (such as a terminal or an editor) that started this app.
                var appDir = Environment.GetEnvironmentVariable("APPDIR");
                if (string.IsNullOrEmpty(appDir) || !exec.StartsWith(appDir.TrimEnd('/') + "/", StringComparison.Ordinal))
                    return null;

                var appImage = Environment.GetEnvironmentVariable("APPIMAGE");
                if (string.IsNullOrEmpty(appImage) || !File.Exists(appImage))
                    return null;

                return File.ResolveLinkTarget(appImage, true)?.FullName ?? appImage;
            }

            return null;
        }

        private static string GetAssetName(string tag)
        {
            var version = tag.TrimStart('v');
            var isArm64 = RuntimeInformation.ProcessArchitecture == Architecture.Arm64;
            return OperatingSystem.IsWindows()
                ? $"sourcegit_{version}.win-{(isArm64 ? "arm64" : "x64")}.zip"
                : $"sourcegit-{version}.linux.{(isArm64 ? "arm64" : "amd64")}.AppImage";
        }

        private static void ReplaceFiles(string sourceDir, string targetDir, string backupDir)
        {
            var backups = new List<(string Target, string Backup)>();
            var installed = new List<string>();

            try
            {
                foreach (var file in Directory.GetFiles(sourceDir, "*", SearchOption.AllDirectories))
                {
                    var relative = Path.GetRelativePath(sourceDir, file);
                    var target = Path.Combine(targetDir, relative);
                    if (File.Exists(target))
                    {
                        // Files in use can not be overwritten or deleted on Windows, but they can be moved.
                        var backup = Path.Combine(backupDir, relative);
                        Directory.CreateDirectory(Path.GetDirectoryName(backup)!);
                        File.Move(target, backup);
                        backups.Add((target, backup));
                    }
                    else
                    {
                        Directory.CreateDirectory(Path.GetDirectoryName(target)!);
                    }

                    File.Move(file, target);
                    installed.Add(target);
                }
            }
            catch
            {
                foreach (var file in installed)
                    File.Delete(file);

                foreach (var (target, backup) in backups)
                    File.Move(backup, target);

                throw;
            }
        }

        private static void TryDeleteDirectory(string dir)
        {
            try
            {
                Directory.Delete(dir, true);
            }
            catch
            {
                // Ignore exceptions. Try again on next startup.
            }
        }

        private const string RELEASE_API = "https://api.github.com/repos/sourcegit-org/sourcegit/releases/tags";
        private const string STAGING_PREFIX = ".sourcegit-update-";
        private const string WINDOWS_EXECUTABLE = "SourceGit.exe";

        private string _target = null;
        private string _stagingDir = null;
        private string _package = null;
    }
}
