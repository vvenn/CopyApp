using System.Text.RegularExpressions;
using CopyApp.Core.Models;

namespace CopyApp.Core.Services;

public sealed record ExclusionEvaluationResult(bool IsExcluded, string? Reason, string? MatchedRuleName = null);

public sealed class ExclusionEvaluator
{
    private static readonly TimeSpan RegexTimeout = TimeSpan.FromMilliseconds(250);

    public ExclusionEvaluationResult Evaluate(
        string? text,
        IReadOnlyCollection<ExclusionRule> rules,
        AppSettings settings,
        bool isPasswordField = false)
    {
        if (isPasswordField && settings.BlockPasswordFields)
        {
            return new ExclusionEvaluationResult(true, "PasswordField");
        }

        if (string.IsNullOrWhiteSpace(text))
        {
            return new ExclusionEvaluationResult(true, "EmptyOrWhitespace");
        }

        if (text.Length < Math.Max(1, settings.MinCopyLength))
        {
            return new ExclusionEvaluationResult(true, "BelowMinLength");
        }

        if (settings.MaxCopyLength > 0 && text.Length > settings.MaxCopyLength)
        {
            return new ExclusionEvaluationResult(true, "AboveMaxLength");
        }

        foreach (var rule in rules)
        {
            if (!rule.IsEnabled || string.IsNullOrEmpty(rule.Pattern))
            {
                continue;
            }

            if (MatchesRule(text, rule))
            {
                return new ExclusionEvaluationResult(true, $"Rule:{rule.MatchType}", rule.Name);
            }
        }

        return new ExclusionEvaluationResult(false, null);
    }

    public static bool TryValidateRegex(string pattern, out string? errorMessage)
    {
        if (string.IsNullOrEmpty(pattern))
        {
            errorMessage = "Pattern is empty.";
            return false;
        }

        try
        {
            _ = new Regex(pattern, RegexOptions.None, RegexTimeout);
            errorMessage = null;
            return true;
        }
        catch (ArgumentException ex)
        {
            errorMessage = ex.Message;
            return false;
        }
    }

    private static bool MatchesRule(string text, ExclusionRule rule)
    {
        var comparison = rule.IsCaseSensitive
            ? StringComparison.Ordinal
            : StringComparison.OrdinalIgnoreCase;

        switch (rule.MatchType)
        {
            case ExclusionMatchType.Exact:
                return string.Equals(text.Trim(), rule.Pattern.Trim(), comparison);

            case ExclusionMatchType.Contains:
                return text.Contains(rule.Pattern, comparison);

            case ExclusionMatchType.Regex:
                try
                {
                    var options = RegexOptions.CultureInvariant |
                                  (rule.IsCaseSensitive ? RegexOptions.None : RegexOptions.IgnoreCase);
                    return Regex.IsMatch(text, rule.Pattern, options, RegexTimeout);
                }
                catch (ArgumentException)
                {
                    return false;
                }
                catch (RegexMatchTimeoutException)
                {
                    return false;
                }

            default:
                return false;
        }
    }
}
