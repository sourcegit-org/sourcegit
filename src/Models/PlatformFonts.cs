using System;

namespace SourceGit.Models
{
    /// <summary>
    ///     Per-platform font defaults.
    ///
    ///     The embedded Inter font is used so every build renders western text identically, but it
    ///     carries no CJK coverage: Chinese characters are then filled in by whatever family the
    ///     platform happens to fall back to, which leaves mixed-script lines with a mismatched
    ///     baseline and weight. Naming an explicit CJK family per platform fixes that without
    ///     embedding a CJK font (which would add 8-15 MB to every build).
    ///
    ///     Only used when the corresponding preference is empty, so whatever the user typed in
    ///     Preferences > Appearance always wins.
    /// </summary>
    public static class PlatformFonts
    {
        /// <summary>UI font for western text, followed by the CJK family to fall back to.</summary>
        public static string DefaultFamily
        {
            get
            {
                if (OperatingSystem.IsWindows())
                    return "Segoe UI,Microsoft YaHei UI";

                if (OperatingSystem.IsMacOS())
                    return "Helvetica Neue,PingFang SC";

                // Linux: only family names that really exist in fontconfig are listed. "Noto Sans"
                // is a fontconfig alias, not a family, so it must not lead the chain.
                return "Noto Sans CJK SC,Source Han Sans SC,DejaVu Sans";
            }
        }

        /// <summary>
        ///     Tail of the monospace list: JetBrains Mono NL is embedded and comes first, these only
        ///     cover the characters it does not have (CJK, and a last-resort system fallback).
        /// </summary>
        public static string MonospaceFallback
        {
            get
            {
                if (OperatingSystem.IsWindows())
                    return "Cascadia Mono,Consolas,Microsoft YaHei UI";

                if (OperatingSystem.IsMacOS())
                    return "Menlo,Monaco,PingFang SC";

                return "Noto Sans Mono CJK SC,DejaVu Sans Mono";
            }
        }

        /// <summary>
        ///     Family handed to Avalonia's FontManagerOptions, which is the default for controls
        ///     that set no font of their own.
        ///
        ///     Windows and macOS ship one guaranteed system family, so a single name is safe there.
        ///     Linux has no such guarantee: "Noto Sans" is not a real family on hosts that only
        ///     install Noto Sans CJK, and Avalonia then fails to build a glyph typeface for the
        ///     default (the failure surfaces deep inside the compositor and kills the window). So
        ///     Linux returns empty and Avalonia falls back to the fontconfig default, while the
        ///     UI keeps its explicit family chain through the Fonts.Default resource.
        /// </summary>
        public static string PrimaryFamily
        {
            get
            {
                if (OperatingSystem.IsLinux())
                    return string.Empty;

                var comma = DefaultFamily.IndexOf(',');
                return comma < 0 ? DefaultFamily : DefaultFamily.Substring(0, comma).Trim();
            }
        }

        /// <summary>
        ///     Same DIP size reads larger on Linux: fontconfig resolves a slightly bigger x-height
        ///     than DirectWrite, so 13 there looks like 14+ does on Windows. 12 keeps both builds
        ///     visually similar at the default 100% scaling.
        /// </summary>
        public static double DefaultFontSize => OperatingSystem.IsLinux() ? 12.0 : 13.0;
    }
}
