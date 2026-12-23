// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.Extensions;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using Octokit;

internal static class GithubReleaseExtensions
{
    /// <summary>
    ///     Gets the latest release newer than the current version.
    /// </summary>
    /// <param name="releases">The available releases.</param>
    /// <param name="currentVersion">The current version, e.g. "2.1.0" or "2.1.0-beta1".</param>
    /// <returns>The latest newer release or <c>null</c> if there is none.</returns>
    /// <remarks>
    ///     Pre-releases are considered only if the current version is a pre-release.
    ///     Releases without packages (assets) are ignored.
    ///     Versions which cannot be parsed (e.g. development builds) are ignored.
    /// </remarks>
    public static Release? GetNewRelease(this IEnumerable<Release> releases, string currentVersion)
    {
        var current = ReleaseVersion.TryParse(currentVersion);
        if (current == null)
        {
            return null;
        }

        bool isPreRelease = current.PreRelease.Length > 0;
        return releases
            .Where(x => !x.Draft && (isPreRelease || !x.Prerelease))
            .Where(x => x.Assets?.Any() == true)
            .Select(x => (Release: x, Version: ReleaseVersion.TryParse(x.TagName)))
            .Where(x => x.Version != null && x.Version.CompareTo(current) > 0)
            .OrderByDescending(x => x.Version)
            .Select(x => x.Release)
            .FirstOrDefault();
    }

    /// <summary>
    ///     Represents a version like "2.1.0" or "2.1.0-beta1".
    /// </summary>
    private sealed class ReleaseVersion : IComparable<ReleaseVersion>
    {
        private ReleaseVersion(Version main, string preRelease)
        {
            this.Main = main;
            this.PreRelease = preRelease;
        }

        public Version Main { get; }

        public string PreRelease { get; }

        public static ReleaseVersion? TryParse(string text)
        {
            var elements = text.Split('-', 2);
            if (!Version.TryParse(elements[0], out var main))
            {
                return null;
            }

            string preRelease = elements.Length > 1 ? elements[1] : string.Empty;
            return new ReleaseVersion(main, preRelease);
        }

        public int CompareTo(ReleaseVersion? other)
        {
            ArgumentNullException.ThrowIfNull(other);

            int result = this.Main.CompareTo(other.Main);
            return result != 0 ? result : ComparePreRelease(this.PreRelease, other.PreRelease);
        }

        private static int ComparePreRelease(string first, string second)
        {
            if (first == second)
            {
                return 0;
            }

            // the release is greater than any of its pre-releases
            if (first.Length == 0)
            {
                return 1;
            }

            if (second.Length == 0)
            {
                return -1;
            }

            // compare numbers numerically, e.g. "beta10" is greater than "beta9"
            var (firstPrefix, firstNumber) = SplitNumber(first);
            var (secondPrefix, secondNumber) = SplitNumber(second);
            if (firstPrefix == secondPrefix && firstNumber.HasValue && secondNumber.HasValue)
            {
                return firstNumber.Value.CompareTo(secondNumber.Value);
            }

            return string.CompareOrdinal(first, second);
        }

        private static (string Prefix, int? Number) SplitNumber(string text)
        {
            int position = text.Length;
            while (position > 0 && char.IsAsciiDigit(text[position - 1]))
            {
                position--;
            }

            return int.TryParse(text[position..], NumberStyles.None, CultureInfo.InvariantCulture, out int number)
                ? (text[..position], number)
                : (text, null);
        }
    }
}
