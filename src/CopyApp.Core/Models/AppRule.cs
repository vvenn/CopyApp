namespace CopyApp.Core.Models;

public sealed class AppRule
{
    public long Id { get; set; }
    public string ProcessName { get; set; } = string.Empty;
    public string DisplayName { get; set; } = string.Empty;
    public string? ExecutablePath { get; set; }
    public AppListType ListType { get; set; } = AppListType.Whitelist;
    public bool IsAutoDiscovered { get; set; }
    public DateTimeOffset UpdatedAtUtc { get; set; }
}
