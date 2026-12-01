namespace OfflinePhotoManager.Api.Data;

public sealed class Person
{
    public Guid Id { get; set; }
    public required string LibraryRoot { get; set; }
    public required string Name { get; set; }
    public required string NameKey { get; set; }
    public DateTime CreatedUtc { get; set; }
}
