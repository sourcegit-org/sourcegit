namespace SourceGit.Tests
{
    /// <summary>A disposable directory owned by this test process.</summary>
    internal sealed class TestDirectory : IDisposable
    {
        public TestDirectory(string prefix = "test")
        {
            Path = System.IO.Path.Combine(TestAppBuilder.TemporaryDirectory, $"{prefix}-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public string WriteFile(string relativePath, string content)
        {
            var path = Resolve(relativePath);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllText(path, content);
            return path;
        }

        public string WriteBytes(string relativePath, byte[] contents)
        {
            var path = Resolve(relativePath);
            Directory.CreateDirectory(System.IO.Path.GetDirectoryName(path)!);
            File.WriteAllBytes(path, contents);
            return path;
        }

        public string CreateDirectory(string relativePath)
        {
            var path = Resolve(relativePath);
            Directory.CreateDirectory(path);
            return path;
        }

        public void Dispose() => Delete(Path);

        public static void Delete(string path)
        {
            var root = System.IO.Path.GetFullPath(TestAppBuilder.TemporaryDirectory);
            var fullPath = System.IO.Path.GetFullPath(path);
            if (!IsWithin(fullPath, root))
                throw new ArgumentException("Only this test process's directories may be deleted.", nameof(path));

            if (!Directory.Exists(fullPath))
                return;

            // Git makes loose objects read-only on Windows.
            foreach (var file in Directory.EnumerateFiles(fullPath, "*", SearchOption.AllDirectories))
                File.SetAttributes(file, FileAttributes.Normal);

            Directory.Delete(fullPath, true);
        }

        private string Resolve(string relativePath)
        {
            var fullPath = System.IO.Path.GetFullPath(System.IO.Path.Combine(Path, relativePath));
            if (!IsWithin(fullPath, Path))
                throw new ArgumentException("The path must remain inside this test directory.", nameof(relativePath));
            return fullPath;
        }

        private static bool IsWithin(string path, string root)
        {
            var comparison = OperatingSystem.IsWindows() ? StringComparison.OrdinalIgnoreCase : StringComparison.Ordinal;
            return path.Equals(root, comparison) || path.StartsWith(root + System.IO.Path.DirectorySeparatorChar, comparison);
        }
    }
}
