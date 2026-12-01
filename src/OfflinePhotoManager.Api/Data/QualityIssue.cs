namespace OfflinePhotoManager.Api.Data;

public sealed class QualityIssue
{
    public Guid Id { get; set; }
    public Guid AnalysisJobId { get; set; }
    public required string LibraryRoot { get; set; }
    public Guid MediaItemId { get; set; }
    public required string IssueType { get; set; }
    public double MetricValue { get; set; }
    public DateTime CreatedUtc { get; set; }
}
