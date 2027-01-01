using System;
using System.Collections.Generic;
using System.Globalization;

namespace SourceGit.Models
{
    public enum GitFlowVersion
    {
        None = 0,
        Legacy,
        Next,
    }

    public enum GitFlowBranchType
    {
        None = 0,
        Feature,
        Release,
        Hotfix,
    }

    public class GitFlow
    {
        public string ProductionBranch { get; set; } = string.Empty;
        public string DevelopmentBranch { get; set; } = string.Empty;
        public string FeaturePrefix { get; set; } = string.Empty;
        public string ReleasePrefix { get; set; } = string.Empty;
        public string HotfixPrefix { get; set; } = string.Empty;
        public string VersionTagPrefix { get; set; } = string.Empty;

        public void Parse(Dictionary<string, string> config)
        {
            // Reset to default values
            ProductionBranch = string.Empty;
            DevelopmentBranch = string.Empty;
            FeaturePrefix = string.Empty;
            ReleasePrefix = string.Empty;
            HotfixPrefix = string.Empty;
            VersionTagPrefix = string.Empty;

            // Try to parse `git-flow-next` style configuration first if the `git-flow-next` is installed.
            if (Native.OS.GitFlowVersion == GitFlowVersion.Next &&
                config.TryGetValue("gitflow.initialized", out var initialized) &&
                initialized.Equals("true", StringComparison.OrdinalIgnoreCase))
            {
                foreach (var kv in config)
                {
                    if (!kv.Key.StartsWith("gitflow.branch.", StringComparison.Ordinal))
                        continue;

                    if (kv.Key.EndsWith(".type", StringComparison.Ordinal) && kv.Value.Equals("base", StringComparison.Ordinal))
                    {
                        var b = kv.Key.Substring("gitflow.branch.".Length, kv.Key.Length - "gitflow.branch.".Length - ".type".Length);
                        if (config.ContainsKey($"gitflow.branch.{b}.parent"))
                            DevelopmentBranch = b;
                        else
                            ProductionBranch = b;
                    }
                    else if (kv.Key.EndsWith(".prefix", StringComparison.Ordinal))
                    {
                        var t = kv.Key.Substring("gitflow.branch.".Length, kv.Key.Length - "gitflow.branch.".Length - ".prefix".Length);
                        if (t.Equals("feature", StringComparison.Ordinal))
                            FeaturePrefix = kv.Value;
                        else if (t.Equals("release", StringComparison.Ordinal))
                            ReleasePrefix = kv.Value;
                        else if (t.Equals("hotfix", StringComparison.Ordinal))
                            HotfixPrefix = kv.Value;
                    }
                    else if (kv.Key.EndsWith(".tagprefix", StringComparison.Ordinal))
                    {
                        var t = kv.Key.Substring("gitflow.branch.".Length, kv.Key.Length - "gitflow.branch.".Length - ".tagprefix".Length);
                        if (t.Equals("release", StringComparison.Ordinal) || t.Equals("hotfix", StringComparison.Ordinal))
                            VersionTagPrefix = kv.Value;
                    }
                }
            }

            // Fall back to `git-flow` style configuration if `git-flow-next` style is not valid.
            if (!IsValid)
            {
                if (config.TryGetValue("gitflow.branch.master", out var masterName))
                    ProductionBranch = masterName;
                if (config.TryGetValue("gitflow.branch.develop", out var developName))
                    DevelopmentBranch = developName;
                if (config.TryGetValue("gitflow.prefix.feature", out var featurePrefix))
                    FeaturePrefix = featurePrefix;
                if (config.TryGetValue("gitflow.prefix.release", out var releasePrefix))
                    ReleasePrefix = releasePrefix;
                if (config.TryGetValue("gitflow.prefix.hotfix", out var hotfixPrefix))
                    HotfixPrefix = hotfixPrefix;
                if (config.TryGetValue("gitflow.prefix.versiontag", out var versionTagPrefix))
                    VersionTagPrefix = versionTagPrefix;
            }
        }

        public bool IsValid
        {
            get
            {
                return !string.IsNullOrEmpty(ProductionBranch) &&
                    !string.IsNullOrEmpty(DevelopmentBranch) &&
                    !string.IsNullOrEmpty(FeaturePrefix) &&
                    !string.IsNullOrEmpty(ReleasePrefix) &&
                    !string.IsNullOrEmpty(HotfixPrefix);
            }
        }

        public string GetPrefix(GitFlowBranchType type)
        {
            return type switch
            {
                GitFlowBranchType.Feature => FeaturePrefix,
                GitFlowBranchType.Release => ReleasePrefix,
                GitFlowBranchType.Hotfix => HotfixPrefix,
                _ => string.Empty,
            };
        }

        /// <summary>
        ///     Suggests the name of the next release/hotfix, based on the highest `major.minor.patch` version tag.
        ///     A release bumps the minor number (and resets the patch number), a hotfix bumps the patch number.
        /// </summary>
        /// <returns>The suggested name (without branch prefix), or null if there is nothing to suggest.</returns>
        public string SuggestNextVersion(GitFlowBranchType type, List<Tag> tags)
        {
            if (type != GitFlowBranchType.Release && type != GitFlowBranchType.Hotfix)
                return null;

            if (tags == null)
                return null;

            var found = false;
            var major = 0;
            var minor = 0;
            var patch = 0;

            foreach (var tag in tags)
            {
                var name = tag.Name;
                if (!string.IsNullOrEmpty(VersionTagPrefix))
                {
                    if (!name.StartsWith(VersionTagPrefix, StringComparison.Ordinal))
                        continue;

                    name = name.Substring(VersionTagPrefix.Length);
                }

                var parts = name.Split('.');
                if (parts.Length != 3 ||
                    !int.TryParse(parts[0], NumberStyles.None, CultureInfo.InvariantCulture, out var a) ||
                    !int.TryParse(parts[1], NumberStyles.None, CultureInfo.InvariantCulture, out var b) ||
                    !int.TryParse(parts[2], NumberStyles.None, CultureInfo.InvariantCulture, out var c))
                    continue;

                if (!found || a > major || (a == major && (b > minor || (b == minor && c > patch))))
                {
                    found = true;
                    major = a;
                    minor = b;
                    patch = c;
                }
            }

            if (!found)
                return null;

            return type == GitFlowBranchType.Release
                ? $"{major}.{minor + 1}.0"
                : $"{major}.{minor}.{patch + 1}";
        }
    }
}
