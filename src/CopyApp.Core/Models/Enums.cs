namespace CopyApp.Core.Models;

public enum AppListType
{
    Whitelist = 0,
    Blacklist = 1
}

public enum AppListPolicyMode
{
    WhitelistOnly = 0,
    AllowAllExceptBlacklist = 1
}

public enum ExclusionMatchType
{
    Contains = 0,
    Exact = 1,
    Regex = 2
}

public enum AppThemeMode
{
    System = 0,
    Light = 1,
    Dark = 2
}
