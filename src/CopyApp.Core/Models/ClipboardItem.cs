namespace CopyApp.Core.Models;

public sealed class ClipboardItem
{
    public long Id { get; set; }
    public string Content { get; set; } = string.Empty;
    public string PreviewText { get; set; } = string.Empty;
    public string ContentHash { get; set; } = string.Empty;
    public string? SourceProcessName { get; set; }
    public string? SourceAppDisplayName { get; set; }
    public string? SourceWindowTitle { get; set; }
    public DateTimeOffset CreatedAtUtc { get; set; }
    public DateTimeOffset LastUsedAtUtc { get; set; }
    public bool IsPinned { get; set; }
}
