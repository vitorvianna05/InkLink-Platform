namespace InkLink.Catalog.Domain;

public sealed class Studio
{
    private Studio() { }
    public Guid Id { get; private set; }
    public string Name { get; private set; } = string.Empty;

    public static Studio Create(string? name) => new() { Id = Guid.CreateVersion7(), Name = ValidName(name) };

    public void Rename(string? name) => Name = ValidName(name);

    private static string ValidName(string? name)
    {
        var value = CatalogGuard.Text(name, 160, "name");
        if (SearchText.Normalize(value).Length == 0) throw new InvalidCatalogData("name", "Studio name must contain letters or digits.");
        return value;
    }
}

public sealed class ArtistStudio
{
    private ArtistStudio() { }
    public Guid ArtistId { get; private set; }
    public Guid StudioId { get; private set; }
    public ArtistStudio(Guid artistId, Guid studioId)
    {
        if (artistId == Guid.Empty || studioId == Guid.Empty) throw new InvalidCatalogData("association", "Artist and studio are required.");
        ArtistId = artistId;
        StudioId = studioId;
    }
}
