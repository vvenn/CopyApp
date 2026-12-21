namespace CopyApp.Core.Models;

public sealed class ExclusionRule
{
    public long Id { get; set; }
    public string Name { get; set; } = string.Empty;
    public string Pattern { get; set; } = string.Empty;
    public ExclusionMatchType MatchType { get; set; } = ExclusionMatchType.Contains;
    public bool IsCaseSensitive { get; set; }
    public bool IsEnabled { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; }
}
