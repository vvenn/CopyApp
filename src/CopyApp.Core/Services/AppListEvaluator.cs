using CopyApp.Core.Models;

namespace CopyApp.Core.Services;

public sealed record AppEvaluationResult(bool IsAllowed, string Reason);

public sealed class AppListEvaluator
{
    public static string NormalizeProcessName(string? processNameOrPath)
    {
        if (string.IsNullOrWhiteSpace(processNameOrPath))
        {
            return string.Empty;
        }

        var trimmed = processNameOrPath.Trim().Trim('"');
        var fileName = Path.GetFileName(trimmed);
        if (fileName.EndsWith(".exe", StringComparison.OrdinalIgnoreCase))
        {
            fileName = fileName[..^4];
        }

        return fileName.Trim().ToLowerInvariant();
    }

    public AppEvaluationResult Evaluate(
        string? processName,
        IReadOnlyCollection<AppRule> rules,
        AppListPolicyMode policyMode)
    {
        var normalized = NormalizeProcessName(processName);
        if (string.IsNullOrEmpty(normalized))
        {
            return policyMode == AppListPolicyMode.AllowAllExceptBlacklist
                ? new AppEvaluationResult(true, "UnknownProcessAllowedByPolicy")
                : new AppEvaluationResult(false, "UnknownProcessBlockedByWhitelistPolicy");
        }

        // Never auto-copy from CopyApp itself.
        if (normalized is "copyapp")
        {
            return new AppEvaluationResult(false, "SelfProcess");
        }

        // Blacklist ALWAYS wins, regardless of policy or duplicate entries.
        if (rules.Any(r =>
                r.ListType == AppListType.Blacklist &&
                NormalizeProcessName(r.ProcessName) == normalized))
        {
            return new AppEvaluationResult(false, "Blacklisted");
        }

        var isWhitelisted = rules.Any(r =>
            r.ListType == AppListType.Whitelist &&
            NormalizeProcessName(r.ProcessName) == normalized);

        if (policyMode == AppListPolicyMode.WhitelistOnly)
        {
            return isWhitelisted
                ? new AppEvaluationResult(true, "Whitelisted")
                : new AppEvaluationResult(false, "NotInWhitelist");
        }

        return new AppEvaluationResult(true, isWhitelisted ? "Whitelisted" : "AllowedByDefaultPolicy");
    }
}
