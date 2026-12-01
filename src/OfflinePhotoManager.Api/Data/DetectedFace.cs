namespace OfflinePhotoManager.Api.Data;

public sealed class DetectedFace
{
    public Guid Id { get; set; }
    public Guid AnalysisJobId { get; set; }
    public required string LibraryRoot { get; set; }
    public Guid MediaItemId { get; set; }
    public float X { get; set; }
    public float Y { get; set; }
    public float Width { get; set; }
    public float Height { get; set; }
    public required byte[] Embedding { get; set; }
    public DateTime CreatedUtc { get; set; }
}
