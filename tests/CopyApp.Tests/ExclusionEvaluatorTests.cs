using CopyApp.Core.Models;
using CopyApp.Core.Services;
using Xunit;

namespace CopyApp.Tests;

public sealed class ExclusionEvaluatorTests
{
    private readonly ExclusionEvaluator _evaluator = new();
    private readonly AppSettings _settings = new() { BlockPasswordFields = true, MinCopyLength = 1, MaxCopyLength = 1000 };

    [Fact]
    public void PasswordField_IsAlwaysBlockedWhenEnabled()
    {
        var result = _evaluator.Evaluate("MySecret123", Array.Empty<ExclusionRule>(), _settings, isPasswordField: true);
        Assert.True(result.IsExcluded);
        Assert.Equal("PasswordField", result.Reason);
    }

    [Fact]
    public void ExactRule_BlocksMatchingText()
    {
        var rules = new[]
        {
            new ExclusionRule { Name = "PinCode", Pattern = "4829", MatchType = ExclusionMatchType.Exact, IsEnabled = true }
        };

        Assert.True(_evaluator.Evaluate("  4829  ", rules, _settings).IsExcluded);
        Assert.False(_evaluator.Evaluate("48290", rules, _settings).IsExcluded);
    }

    [Fact]
    public void ContainsRule_RespectsCaseSensitivity()
    {
        var rules = new[]
        {
            new ExclusionRule { Name = "SecretToken", Pattern = "SECRET_KEY", MatchType = ExclusionMatchType.Contains, IsCaseSensitive = true, IsEnabled = true }
        };

        Assert.True(_evaluator.Evaluate("my SECRET_KEY value", rules, _settings).IsExcluded);
        Assert.False(_evaluator.Evaluate("my secret_key value", rules, _settings).IsExcluded);
    }

    [Fact]
    public void RegexRule_BlocksCreditCardNumbers()
    {
        var rules = new[]
        {
            new ExclusionRule { Name = "Card", Pattern = @"\b(?:\d[ -]*?){13,16}\b", MatchType = ExclusionMatchType.Regex, IsEnabled = true }
        };

        var result = _evaluator.Evaluate("Card: 4111-1111-1111-1111", rules, _settings);
        Assert.True(result.IsExcluded);
        Assert.Equal("Card", result.MatchedRuleName);
    }

    [Fact]
    public void DisabledRule_DoesNotBlock()
    {
        var rules = new[]
        {
            new ExclusionRule { Name = "Disabled", Pattern = "secret", MatchType = ExclusionMatchType.Contains, IsEnabled = false }
        };

        Assert.False(_evaluator.Evaluate("secret phrase", rules, _settings).IsExcluded);
    }

    [Fact]
    public void TryValidateRegex_RejectsInvalidPattern()
    {
        Assert.False(ExclusionEvaluator.TryValidateRegex("[unclosed(", out var err));
        Assert.NotNull(err);
        Assert.True(ExclusionEvaluator.TryValidateRegex(@"^\d{4}$", out _));
    }
}
