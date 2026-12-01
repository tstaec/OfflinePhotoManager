namespace OfflinePhotoManager.Api.Data;

public sealed class ReorganizationPlan
{
    public Guid Id { get; set; }
    public required string LibraryRoot { get; set; }
    public required string TargetRoot { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime UpdatedUtc { get; set; }
}
