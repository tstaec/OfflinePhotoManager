namespace OfflinePhotoManager.Api.Data;

public sealed class ReorganizationAssignment
{
    public Guid PlanId { get; set; }
    public Guid MediaItemId { get; set; }
    public required string FolderPath { get; set; }
}
