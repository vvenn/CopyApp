using CopyApp.Core.Models;

namespace CopyApp.Core.Services;

public sealed record SelectionDecision(
    bool ShouldCopy,
    string? BlockReason,
    string? MatchedExclusionRuleName = null,
    string? PreviewText = null);

public sealed class SelectionDecisionEngine
{
    private readonly AppListEvaluator _appListEvaluator;
    private readonly ExclusionEvaluator _exclusionEvaluator;

    public SelectionDecisionEngine(
        AppListEvaluator? appListEvaluator = null,
        ExclusionEvaluator? exclusionEvaluator = null)
    {
        _appListEvaluator = appListEvaluator ?? new AppListEvaluator();
        _exclusionEvaluator = exclusionEvaluator ?? new ExclusionEvaluator();
    }

    public AppEvaluationResult CanCaptureFromApp(
        string? processName,
        IReadOnlyCollection<AppRule> appRules,
        AppSettings settings)
    {
        if (!settings.IsAutoCopyEnabled)
        {
            return new AppEvaluationResult(false, "AutoCopyDisabled");
        }

        return _appListEvaluator.Evaluate(processName, appRules, settings.ListPolicyMode);
    }

    public SelectionDecision EvaluateCapturedText(
        string? processName,
        string? capturedText,
        bool isPasswordField,
        IReadOnlyCollection<AppRule> appRules,
        IReadOnlyCollection<ExclusionRule> exclusionRules,
        AppSettings settings)
    {
        var appEval = CanCaptureFromApp(processName, appRules, settings);
        if (!appEval.IsAllowed)
        {
            return new SelectionDecision(false, appEval.Reason);
        }

        var exclusionEval = _exclusionEvaluator.Evaluate(capturedText, exclusionRules, settings, isPasswordField);
        if (exclusionEval.IsExcluded)
        {
            return new SelectionDecision(false, exclusionEval.Reason, exclusionEval.MatchedRuleName);
        }

        var preview = TextPreviewFormatter.Format(capturedText, settings.TrayPreviewLength);
        return new SelectionDecision(true, null, null, preview);
    }
}
