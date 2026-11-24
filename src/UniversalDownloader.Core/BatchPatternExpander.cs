using System.Text.RegularExpressions;

namespace UniversalDownloader.Core;

/// <summary>
/// Expands URL patterns with numeric [001-100] and alphabetic [a-z] brackets into lists of concrete URLs.
/// Example: "https://example.com/img_[01-03].jpg" -> ["...img_01.jpg", "...img_02.jpg", "...img_03.jpg"]
/// </summary>
public static class BatchPatternExpander
{
    private static readonly Regex PatternBracketRegex = new Regex(@"\[(?:(\d+)-(\d+)|([a-zA-Z])-([a-zA-Z]))\]", RegexOptions.Compiled);

    /// <summary>
    /// Checks whether the string contains an expandable range pattern.
    /// </summary>
    public static bool HasPattern(string input)
    {
        if (string.IsNullOrWhiteSpace(input)) return false;
        return PatternBracketRegex.IsMatch(input);
    }

    /// <summary>
    /// Expands bracket range patterns into a list of URLs.
    /// </summary>
    public static List<string> ExpandPattern(string template, int maxItems = 2000)
    {
        if (string.IsNullOrWhiteSpace(template)) return new List<string>();

        var matches = PatternBracketRegex.Matches(template);
        if (matches.Count == 0)
        {
            return new List<string> { template.Trim() };
        }

        var results = new List<string> { template };

        foreach (Match match in matches)
        {
            var replacementOptions = new List<string>();

            if (match.Groups[1].Success && match.Groups[2].Success)
            {
                // Numeric range with leading-zero preservation
                string startStr = match.Groups[1].Value;
                string endStr = match.Groups[2].Value;

                if (long.TryParse(startStr, out long start) && long.TryParse(endStr, out long end))
                {
                    int width = Math.Max(startStr.Length, endStr.Length);
                    bool padZeros = startStr.StartsWith("0") || endStr.StartsWith("0");

                    long step = start <= end ? 1 : -1;
                    long count = Math.Abs(end - start) + 1;
                    if (count > maxItems)
                    {
                        throw new InvalidOperationException($"Pattern range [{startStr}-{endStr}] exceeds maximum limit of {maxItems} items.");
                    }

                    for (long val = start; ; val += step)
                    {
                        string token = padZeros ? val.ToString($"D{width}") : val.ToString();
                        replacementOptions.Add(token);
                        if (val == end) break;
                    }
                }
            }
            else if (match.Groups[3].Success && match.Groups[4].Success)
            {
                // Alphabetic range
                char startChar = match.Groups[3].Value[0];
                char endChar = match.Groups[4].Value[0];

                int step = startChar <= endChar ? 1 : -1;
                for (int c = startChar; ; c += step)
                {
                    replacementOptions.Add(((char)c).ToString());
                    if (c == endChar) break;
                }
            }

            if (replacementOptions.Count == 0) continue;

            var newResults = new List<string>();
            foreach (var current in results)
            {
                // Replace only the first occurrence of this exact match pattern
                int index = current.IndexOf(match.Value, StringComparison.Ordinal);
                if (index >= 0)
                {
                    foreach (var opt in replacementOptions)
                    {
                        if (newResults.Count >= maxItems)
                        {
                            throw new InvalidOperationException($"Expanded batch size exceeds maximum limit of {maxItems} URLs.");
                        }
                        string next = current.Substring(0, index) + opt + current.Substring(index + match.Value.Length);
                        newResults.Add(next);
                    }
                }
                else
                {
                    newResults.Add(current);
                }
            }

            results = newResults;
        }

        return results;
    }
}
