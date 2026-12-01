namespace OfflinePhotoManager.Api.Data;

public sealed class ReorganizationFolder
{
    public Guid PlanId { get; set; }
    public required string RelativePath { get; set; }
}
