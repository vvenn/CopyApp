using CopyApp.Core.Models;
using CopyApp.Core.Services;
using Xunit;

namespace CopyApp.Tests;

public sealed class AppListEvaluatorTests
{
    private readonly AppListEvaluator _evaluator = new();

    [Fact]
    public void Blacklist_AlwaysOverridesWhitelist()
    {
        var rules = new[]
        {
            new AppRule { ProcessName = "keepass", DisplayName = "KeePass", ListType = AppListType.Whitelist },
            new AppRule { ProcessName = "KeePass.exe", DisplayName = "KeePass", ListType = AppListType.Blacklist }
        };

        var result = _evaluator.Evaluate("C:\\Program Files\\KeePass\\KeePass.exe", rules, AppListPolicyMode.WhitelistOnly);
        Assert.False(result.IsAllowed);
        Assert.Equal("Blacklisted", result.Reason);
    }

    [Fact]
    public void WhitelistOnlyPolicy_BlocksUnknownApps()
    {
        var rules = new[]
        {
            new AppRule { ProcessName = "notepad", DisplayName = "Notepad", ListType = AppListType.Whitelist }
        };

        Assert.True(_evaluator.Evaluate("notepad.exe", rules, AppListPolicyMode.WhitelistOnly).IsAllowed);
        Assert.False(_evaluator.Evaluate("unknownapp.exe", rules, AppListPolicyMode.WhitelistOnly).IsAllowed);
    }

    [Fact]
    public void AllowAllExceptBlacklistPolicy_AllowsUnknownApps()
    {
        var rules = new[]
        {
            new AppRule { ProcessName = "1password", DisplayName = "1Password", ListType = AppListType.Blacklist }
        };

        Assert.True(_evaluator.Evaluate("unknownapp.exe", rules, AppListPolicyMode.AllowAllExceptBlacklist).IsAllowed);
        Assert.False(_evaluator.Evaluate("1password.exe", rules, AppListPolicyMode.AllowAllExceptBlacklist).IsAllowed);
    }

    [Fact]
    public void SelfProcess_IsNeverAllowed()
    {
        var rules = new[]
        {
            new AppRule { ProcessName = "copyapp", DisplayName = "CopyApp", ListType = AppListType.Whitelist }
        };

        Assert.False(_evaluator.Evaluate("CopyApp.exe", rules, AppListPolicyMode.AllowAllExceptBlacklist).IsAllowed);
    }
}
