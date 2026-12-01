namespace OfflinePhotoManager.Api.Data;

public sealed class IndexJob
{
    public Guid Id { get; set; }
    public required string LibraryRoot { get; set; }
    public required string Status { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? StartedUtc { get; set; }
    public DateTime? CompletedUtc { get; set; }
    public int DiscoveredCount { get; set; }
    public int ProcessedCount { get; set; }
    public int SkippedCount { get; set; }
    public int FailedCount { get; set; }
    public bool ForceFullVerification { get; set; }
    public string? ErrorMessage { get; set; }
}
