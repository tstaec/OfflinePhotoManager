namespace OfflinePhotoManager.Api.Data;

public sealed class ReorganizationCopyJob
{
    public Guid Id { get; set; }
    public Guid PlanId { get; set; }
    public required string LibraryRoot { get; set; }
    public required string TargetRoot { get; set; }
    public required string Status { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? StartedUtc { get; set; }
    public DateTime? CompletedUtc { get; set; }
    public int TotalCount { get; set; }
    public int ProcessedCount { get; set; }
    public int CopiedCount { get; set; }
    public int FailedCount { get; set; }
    public string? ErrorMessage { get; set; }
}
