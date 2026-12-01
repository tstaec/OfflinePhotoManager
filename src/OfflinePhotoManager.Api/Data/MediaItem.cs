namespace OfflinePhotoManager.Api.Data;

public sealed class MediaItem
{
    public Guid Id { get; set; }
    public required string LibraryRoot { get; set; }
    public required string RelativePath { get; set; }
    public required string FileName { get; set; }
    public required string MediaType { get; set; }
    public long FileSize { get; set; }
    public DateTime LastModifiedUtc { get; set; }
    public DateTime? DateTakenUtc { get; set; }
    public int? Width { get; set; }
    public int? Height { get; set; }
    public string? Sha256 { get; set; }
    public string? VisualSignature { get; set; }
    public string? ThumbnailFileName { get; set; }
    public string? ProcessingError { get; set; }
    public DateTime? MarkedForDeletionUtc { get; set; }
}
