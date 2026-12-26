using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;

namespace SourceGit.Models
{
    /// <summary>
    ///     One entry of the file layer: either a real file or a directory that git reported a
    ///     file below. Because the directory list is derived from the file list, a directory
    ///     with no visible file under it can never appear.
    /// </summary>
    public class RepositoryFileNode
    {
        public string Name { get; set; } = string.Empty;
        public string FullPath { get; set; } = string.Empty;
        public bool IsDirectory { get; set; } = false;
        public List<RepositoryFileNode> Children { get; } = new();

        internal RepositoryFileNode FindChild(string name)
        {
            if (_lookup == null)
                _lookup = new Dictionary<string, RepositoryFileNode>(StringComparer.OrdinalIgnoreCase);

            return _lookup.TryGetValue(name, out var node) ? node : null;
        }

        internal void AddChild(RepositoryFileNode child)
        {
            if (_lookup == null)
                _lookup = new Dictionary<string, RepositoryFileNode>(StringComparer.OrdinalIgnoreCase);

            _lookup[child.Name] = child;
            Children.Add(child);
        }

        internal void SortRecursive()
        {
            Children.Sort((a, b) =>
            {
                if (a.IsDirectory != b.IsDirectory)
                    return a.IsDirectory ? -1 : 1;

                return string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            });

            foreach (var child in Children)
            {
                if (child.IsDirectory)
                    child.SortRecursive();
            }
        }

        private Dictionary<string, RepositoryFileNode> _lookup;
    }

    /// <summary>
    ///     Reads the whole visible file list of a repository once and folds the paths into a
    ///     directory tree. Nothing is truncated: the caller decides how deep to materialise
    ///     view-model nodes, so a repository with thousands of files still costs one git
    ///     process and no UI nodes until a branch is actually expanded.
    /// </summary>
    public static class RepositoryFileIndex
    {
        public static async Task<RepositoryFileNode> BuildAsync(string repoPath, CancellationToken cancellationToken)
        {
            var root = new RepositoryFileNode
            {
                Name = Path.GetFileName(repoPath.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar)),
                FullPath = repoPath,
                IsDirectory = true,
            };

            var command = new Commands.QueryRepositoryFiles(repoPath) { CancellationToken = cancellationToken };
            var paths = await command.GetPathsAsync().ConfigureAwait(false);

            foreach (var path in paths)
            {
                var segments = path.Split('/');
                var cursor = root;

                for (var i = 0; i < segments.Length; i++)
                {
                    var segment = segments[i];
                    if (segment.Length == 0)
                        continue;

                    var isLeaf = i == segments.Length - 1;
                    var existing = cursor.FindChild(segment);
                    if (existing == null)
                    {
                        existing = new RepositoryFileNode
                        {
                            Name = segment,
                            FullPath = Path.Combine(cursor.FullPath, segment),
                            IsDirectory = !isLeaf,
                        };
                        cursor.AddChild(existing);
                    }
                    else if (!isLeaf)
                    {
                        // The same directory can be reached by many files; the first one to
                        // arrive may have been a leaf, so promote it once a real child appears.
                        existing.IsDirectory = true;
                    }

                    cursor = existing;
                }
            }

            root.SortRecursive();
            return root;
        }
    }
}
