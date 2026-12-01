namespace OfflinePhotoManager.Api.Data;

public sealed class DuplicateSuggestion
{
    public Guid Id { get; set; }
    public Guid AnalysisJobId { get; set; }
    public required string LibraryRoot { get; set; }
    public Guid FirstMediaItemId { get; set; }
    public Guid SecondMediaItemId { get; set; }
    public required string MatchType { get; set; }
    public int? HammingDistance { get; set; }
    public string? ReviewDecision { get; set; }
    public DateTime CreatedUtc { get; set; }
    public DateTime? ReviewedUtc { get; set; }
}
