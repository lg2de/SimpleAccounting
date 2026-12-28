// <copyright>
//     Copyright (c) Lukas Grützmacher. All rights reserved.
// </copyright>

namespace lg2de.SimpleAccounting.Infrastructure;

using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using lg2de.SimpleAccounting.Extensions;

/// <summary>
///     Implements the comparison of names, e.g. of accounts and payment recipients.
/// </summary>
internal static class NameSimilarity
{
    private const int MinimalFuzzyLength = 4;
    private const int MinimalReferenceLength = 4;
    private const int YearLength = 4;
    private const int MinimalYear = 1900;
    private const int MaximalYear = 2099;
    private const double MinimalWordSimilarity = 0.8;
    private const double WordWeight = 0.9;

    private static readonly HashSet<string> IgnoredWords =
        ["GMBH", "MBH", "GGMBH", "AG", "KG", "OHG", "GBR", "UG", "SE", "EV", "EG", "CO", "UND", "AND", "ET"];

    /// <summary>
    ///     Compares two names word by word, ignoring the words available in the longer name only.
    /// </summary>
    /// <returns>The similarity between 0 (different) and 1 (equal).</returns>
    public static double Compare(string left, string right)
    {
        var leftWords = GetWords(left);
        var rightWords = GetWords(right);
        var leftCompact = string.Concat(leftWords);
        var rightCompact = string.Concat(rightWords);
        if (leftCompact.Length == 0 || rightCompact.Length == 0)
        {
            return 0;
        }

        var overall = GetRatio(leftCompact, rightCompact);
        var words = GetMatchingLength(leftWords, rightWords)
                    / (double)Math.Min(leftCompact.Length, rightCompact.Length);

        // The overall similarity is the tie-breaker if several names contain the same words.
        return Math.Max(overall, WordWeight * Math.Min(1, words) + (1 - WordWeight) * overall);
    }

    /// <summary>
    ///     Gets the proportion of the name which is found in the text.
    /// </summary>
    public static double GetContained(string name, string text)
    {
        var nameWords = GetWords(name);
        var length = nameWords.Sum(x => x.Length);
        return length == 0 ? 0 : Math.Min(1, GetMatchingLength(nameWords, GetWords(text)) / (double)length);
    }

    /// <summary>
    ///     Gets a value indicating whether the text contains any reference (e.g. invoice number) of the source.
    /// </summary>
    public static bool HasCommonReference(string source, string text)
    {
        var compactText = GetCompact(text);
        return source
            .Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries)
            .Select(GetCompact)
            .Where(x => x.Length >= MinimalReferenceLength && x.Any(char.IsDigit) && !IsYear(x))
            .Any(x => compactText.Contains(x, StringComparison.Ordinal));
    }

    private static bool IsYear(string word) =>
        word.Length == YearLength
        && int.TryParse(word, NumberStyles.None, CultureInfo.InvariantCulture, out var year)
        && year is >= MinimalYear and <= MaximalYear;

    private static int GetMatchingLength(IEnumerable<string> words, IEnumerable<string> candidates)
    {
        var remaining = candidates.ToList();
        var length = 0;
        foreach (var word in words)
        {
            var match = remaining.Find(x => x == word) ?? remaining.Find(x => IsSimilar(word, x));
            if (match == null)
            {
                continue;
            }

            remaining.Remove(match);
            length += Math.Min(word.Length, match.Length);
        }

        return length;
    }

    private static bool IsSimilar(string left, string right) =>
        Math.Min(left.Length, right.Length) >= MinimalFuzzyLength
        && !left.Any(char.IsDigit)
        && GetRatio(left, right) >= MinimalWordSimilarity;

    private static double GetRatio(string left, string right) =>
        1 - left.LevenshteinDistance(right) / (double)Math.Max(left.Length, right.Length);

    private static string GetCompact(string text) => string.Concat(SplitWords(text));

    private static List<string> GetWords(string text)
    {
        var words = SplitWords(text);
        var relevant = words.Where(x => x.Length > 1 && !IgnoredWords.Contains(x)).ToList();
        return relevant.Count > 0 ? relevant : words;
    }

    private static List<string> SplitWords(string text)
    {
        var builder = new StringBuilder();
        foreach (var character in (text ?? string.Empty).ToUpperInvariant())
        {
            // banks often do not support umlauts
            _ = character switch
            {
                'Ä' => builder.Append("AE"),
                'Ö' => builder.Append("OE"),
                'Ü' => builder.Append("UE"),
                'ß' or 'ẞ' => builder.Append("SS"),
                _ => builder.Append(char.IsLetterOrDigit(character) ? character : ' ')
            };
        }

        return builder.ToString().Split(' ', StringSplitOptions.RemoveEmptyEntries).ToList();
    }
}
