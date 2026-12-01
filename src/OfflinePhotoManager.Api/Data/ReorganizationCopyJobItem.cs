namespace OfflinePhotoManager.Api.Data;

public sealed class ReorganizationCopyJobItem
{
    public Guid JobId { get; set; }
    public Guid MediaItemId { get; set; }
    public required string SourceRelativePath { get; set; }
    public required string DestinationRelativePath { get; set; }
    public long SourceFileSize { get; set; }
    public DateTime SourceLastModifiedUtc { get; set; }
    public required string Status { get; set; }
    public string? ErrorMessage { get; set; }
}
