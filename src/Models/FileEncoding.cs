using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;

namespace SourceGit.Models
{
    /// <summary>
    ///     One `[path:...]` rule parsed from the `.gitencoding` file in the repository root.
    /// </summary>
    public class FileEncodingRule(string path, string name, Encoding strict, Encoding lenient)
    {
        /// <summary>
        ///     Normalized repository-relative path (no leading/trailing `/`). Empty means the repository root.
        /// </summary>
        public string Path { get; } = path;
        public string Name { get; } = name;
        public Encoding Strict { get; } = strict;
        public Encoding Lenient { get; } = lenient;
    }

    /// <summary>
    ///     Path to encoding mapping declared by the `.gitencoding` file in the repository root.
    ///     Only used to decode bytes for display purposes (diff, file preview and file history).
    /// </summary>
    public class FileEncodingMap
    {
        public const string FILE_NAME = ".gitencoding";
        public const string DEFAULT_NAME = "utf-8";

        public static FileEncodingMap Empty { get; } = new FileEncodingMap();

        /// <summary>
        ///     Find the rule that should be used to decode the given file.
        ///     The longest matched path wins and an exact file rule always wins over a directory rule.
        /// </summary>
        public FileEncodingRule Resolve(string filePath)
        {
            if (_rules.Count == 0)
                return Default;

            var path = NormalizePath(filePath);
            FileEncodingRule found = null;
            var foundRank = -1;
            var foundLength = -1;

            foreach (var rule in _rules)
            {
                int rank;
                if (rule.Path.Length == 0)
                {
                    rank = 0;
                }
                else if (path.Equals(rule.Path, StringComparison.Ordinal))
                {
                    rank = 2;
                }
                else if (IsSubPath(path, rule.Path))
                {
                    rank = 1;
                }
                else
                {
                    continue;
                }

                if (rank > foundRank || (rank == foundRank && rule.Path.Length >= foundLength))
                {
                    found = rule;
                    foundRank = rank;
                    foundLength = rule.Path.Length;
                }
            }

            return found ?? Default;
        }

        /// <summary>
        ///     Read and cache the `.gitencoding` file of the given repository. Returns an empty map when
        ///     the file is missing or cannot be parsed.
        /// </summary>
        public static FileEncodingMap Get(string repo)
        {
            if (string.IsNullOrEmpty(repo))
                return Empty;

            var file = System.IO.Path.Combine(repo, FILE_NAME);
            DateTime stamp;
            try
            {
                var info = new FileInfo(file);
                if (!info.Exists)
                {
                    CACHE.TryRemove(repo, out _);
                    return Empty;
                }

                stamp = info.LastWriteTimeUtc;
            }
            catch
            {
                return Empty;
            }

            if (CACHE.TryGetValue(repo, out var cached) && cached.Stamp == stamp)
                return cached.Map;

            try
            {
                var map = Parse(File.ReadAllText(file));
                CACHE[repo] = new Cache(stamp, map);
                return map;
            }
            catch
            {
                return Empty;
            }
        }

        public static FileEncodingMap Parse(string content)
        {
            EnsureCodePages();

            var map = new FileEncodingMap();
            if (string.IsNullOrEmpty(content))
                return map;

            string sectionPath = null;
            foreach (var raw in content.Split('\n'))
            {
                var line = raw.Trim();
                if (line.Length == 0 || line[0] == '#' || line[0] == ';')
                    continue;

                if (line[0] == '[' && line[^1] == ']')
                {
                    var section = line[1..^1].Trim();
                    sectionPath = section.StartsWith(SECTION_PREFIX, StringComparison.OrdinalIgnoreCase) ?
                        NormalizePath(section[SECTION_PREFIX.Length..]) :
                        null;
                    continue;
                }

                var idx = line.IndexOf('=');
                if (idx <= 0 || sectionPath == null)
                    continue;

                if (!line[..idx].Trim().Equals(KEY_ENCODING, StringComparison.OrdinalIgnoreCase))
                    continue;

                var rule = CreateRule(sectionPath, line[(idx + 1)..].Trim());
                if (rule == null)
                    continue;

                map._rules.RemoveAll(x => x.Path.Equals(rule.Path, StringComparison.Ordinal));
                map._rules.Add(rule);
            }

            return map;
        }

        /// <summary>
        ///     Normalize a path to the form used by rules : `/` as separator, no leading or trailing `/`.
        /// </summary>
        public static string NormalizePath(string path)
        {
            if (string.IsNullOrEmpty(path))
                return string.Empty;

            var normalized = path.Replace('\\', '/').Trim();
            while (normalized.StartsWith("./", StringComparison.Ordinal))
                normalized = normalized[2..];

            return normalized.Trim('/');
        }

        private static bool IsSubPath(string path, string dir)
        {
            return path.Length > dir.Length &&
                path[dir.Length] == '/' &&
                path.StartsWith(dir, StringComparison.Ordinal);
        }

        private static FileEncodingRule CreateRule(string path, string name)
        {
            if (string.IsNullOrEmpty(name))
                return null;

            var strict = CreateEncoding(name, true);
            var lenient = CreateEncoding(name, false);
            if (strict == null || lenient == null)
                return null;

            return new FileEncodingRule(path, lenient.WebName, strict, lenient);
        }

        private static Encoding CreateEncoding(string name, bool throwOnInvalidBytes)
        {
            EnsureCodePages();

            try
            {
                return throwOnInvalidBytes ?
                    Encoding.GetEncoding(name, EncoderFallback.ExceptionFallback, DecoderFallback.ExceptionFallback) :
                    Encoding.GetEncoding(name);
            }
            catch
            {
                return null;
            }
        }

        private static void EnsureCodePages()
        {
            if (_codePagesRegistered)
                return;

            Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);
            _codePagesRegistered = true;
        }

        private static FileEncodingRule CreateDefault()
        {
            return CreateRule(string.Empty, DEFAULT_NAME) ?? new FileEncodingRule(string.Empty, DEFAULT_NAME, Encoding.UTF8, Encoding.UTF8);
        }

        private class Cache(DateTime stamp, FileEncodingMap map)
        {
            public DateTime Stamp { get; } = stamp;
            public FileEncodingMap Map { get; } = map;
        }

        private const string SECTION_PREFIX = "path:";
        private const string KEY_ENCODING = "encoding";

        private static readonly ConcurrentDictionary<string, Cache> CACHE = new();
        private static readonly FileEncodingRule Default = CreateDefault();
        private static bool _codePagesRegistered = false;

        private readonly List<FileEncodingRule> _rules = [];
    }

    /// <summary>
    ///     Decode raw bytes to text for display. Only the encoding declared in `.gitencoding` is used -
    ///     no detection and no fallback to other encodings is performed.
    /// </summary>
    public static class FileEncodingDecoder
    {
        public static string Decode(byte[] bytes, int offset, int count, FileEncodingRule rule, out bool failed)
        {
            failed = false;

            try
            {
                return rule.Strict.GetString(bytes, offset, count);
            }
            catch (DecoderFallbackException)
            {
                failed = true;
                return rule.Lenient.GetString(bytes, offset, count);
            }
        }

        public static (string Text, bool Failed) DecodeAll(byte[] bytes, FileEncodingRule rule)
        {
            var offset = 0;
            if (rule.Strict.CodePage == UTF8_CODE_PAGE &&
                bytes.Length >= 3 &&
                bytes[0] == 0xEF && bytes[1] == 0xBB && bytes[2] == 0xBF)
            {
                offset = 3;
            }

            var text = Decode(bytes, offset, bytes.Length - offset, rule, out var failed);
            return (text, failed);
        }

        public static async Task<(string Text, bool Failed)> ReadAllTextAsync(Stream stream, FileEncodingRule rule)
        {
            using var ms = new MemoryStream();
            await stream.CopyToAsync(ms).ConfigureAwait(false);
            return DecodeAll(ms.ToArray(), rule);
        }

        private const int UTF8_CODE_PAGE = 65001;
    }
}
