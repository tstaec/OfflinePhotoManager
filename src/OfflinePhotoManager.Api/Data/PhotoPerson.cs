namespace OfflinePhotoManager.Api.Data;

public sealed class PhotoPerson
{
    public Guid MediaItemId { get; set; }
    public Guid PersonId { get; set; }
    public DateTime CreatedUtc { get; set; }
}
