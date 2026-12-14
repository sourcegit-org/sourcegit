using System;
using System.Collections.Generic;

namespace SourceGit.Models
{
    public class MergeCollapseResult
    {
        /// <summary>
        ///     Commits that are hidden by collapsed merges.
        /// </summary>
        public HashSet<string> Hidden { get; } = [];

        /// <summary>
        ///     Hidden commit SHA -> SHA of the visible collapsed merge that hides it.
        /// </summary>
        public Dictionary<string, string> Owner { get; } = [];

        /// <summary>
        ///     Visible collapsed merge SHA -> number of commits it hides.
        /// </summary>
        public Dictionary<string, int> Count { get; } = [];
    }

    public static class MergeCollapse
    {
        /// <summary>
        ///     Calculates which commits are hidden when the given merges are collapsed. A commit is visible only if it
        ///     can be reached from a root (a commit without children in the list, or HEAD) when collapsed merges are
        ///     walked through their first parent only.
        /// </summary>
        public static MergeCollapseResult Compute(IReadOnlyList<string> shas, IReadOnlyList<List<string>> parents, ISet<string> collapsed, string headSha)
        {
            var result = new MergeCollapseResult();
            if (collapsed == null || collapsed.Count == 0)
                return result;

            var count = shas.Count;
            var indices = new Dictionary<string, int>(count, StringComparer.Ordinal);
            for (var i = 0; i < count; i++)
                indices[shas[i]] = i;

            var hasChild = new bool[count];
            for (var i = 0; i < count; i++)
            {
                foreach (var p in parents[i])
                {
                    if (indices.TryGetValue(p, out var idx))
                        hasChild[idx] = true;
                }
            }

            var visited = new bool[count];
            var stack = new Stack<int>();
            for (var i = 0; i < count; i++)
            {
                if (!hasChild[i])
                    stack.Push(i);
            }

            if (!string.IsNullOrEmpty(headSha) && indices.TryGetValue(headSha, out var headIdx))
                stack.Push(headIdx);

            while (stack.Count > 0)
            {
                var i = stack.Pop();
                if (visited[i])
                    continue;

                visited[i] = true;

                var ps = parents[i];
                var limit = ps.Count > 1 && collapsed.Contains(shas[i]) ? 1 : ps.Count;
                for (var j = 0; j < limit; j++)
                {
                    if (indices.TryGetValue(ps[j], out var idx) && !visited[idx])
                        stack.Push(idx);
                }
            }

            for (var i = 0; i < count; i++)
            {
                if (!visited[i])
                    result.Hidden.Add(shas[i]);
            }

            // Assign every hidden commit to the first visible collapsed merge (in list order) that reaches it.
            for (var i = 0; i < count; i++)
            {
                var ps = parents[i];
                if (!visited[i] || ps.Count < 2 || !collapsed.Contains(shas[i]))
                    continue;

                var merge = shas[i];
                var owned = 0;
                for (var j = 1; j < ps.Count; j++)
                {
                    if (indices.TryGetValue(ps[j], out var idx))
                        stack.Push(idx);
                }

                while (stack.Count > 0)
                {
                    var k = stack.Pop();
                    var sha = shas[k];
                    if (visited[k] || result.Owner.ContainsKey(sha))
                        continue;

                    result.Owner.Add(sha, merge);
                    owned++;

                    foreach (var p in parents[k])
                    {
                        if (indices.TryGetValue(p, out var idx))
                            stack.Push(idx);
                    }
                }

                result.Count[merge] = owned;
            }

            return result;
        }
    }
}
