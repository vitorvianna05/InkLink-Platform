using InkLink.Catalog.Application.Studios;
using InkLink.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace InkLink.Catalog.Infrastructure.Persistence;

internal sealed class EfStudioAdministrationStore(CatalogDbContext database) : IStudioAdministrationStore
{
    public async Task<IReadOnlyList<StudioDetails>> ListAsync(CancellationToken ct)
    {
        var studios = await database.Studios.AsNoTracking().OrderBy(s => s.Name).ThenBy(s => s.Id).ToListAsync(ct);
        var artists = await LinkedArtistsAsync(null, ct);
        return studios.Select(s => Details(s.Id, s.Name, artists[s.Id])).ToArray();
    }
    public async Task<StudioDetails> CreateAsync(Studio studio, CancellationToken ct)
    {
        database.Studios.Add(studio); await database.SaveChangesAsync(ct); return Details(studio.Id, studio.Name, []);
    }
    public async Task<StudioDetails?> RenameAsync(Guid id, string name, CancellationToken ct)
    {
        var studio = await database.Studios.SingleOrDefaultAsync(s => s.Id == id, ct);
        if (studio is null) return null;
        studio.Rename(name);
        await using var tx = await database.Database.BeginTransactionAsync(ct);
        await database.SaveChangesAsync(ct); await RefreshStudioTermsAsync(id, ct); await tx.CommitAsync(ct);
        return Details(studio.Id, studio.Name, (await LinkedArtistsAsync(id, ct))[id]);
    }
    public async Task<bool> AssociateAsync(Guid studioId, Guid artistId, CancellationToken ct)
    {
        if (!await database.Studios.AnyAsync(s => s.Id == studioId, ct) || !await database.Artists.AnyAsync(a => a.Id == artistId, ct)) return false;
        if (await database.ArtistStudios.AnyAsync(l => l.StudioId == studioId && l.ArtistId == artistId, ct)) return true;
        await using var tx = await database.Database.BeginTransactionAsync(ct);
        database.ArtistStudios.Add(new ArtistStudio(artistId, studioId)); await database.SaveChangesAsync(ct);
        await RefreshArtistStudioTermsAsync(artistId, ct); await tx.CommitAsync(ct); return true;
    }
    public async Task<bool> DisassociateAsync(Guid studioId, Guid artistId, CancellationToken ct)
    {
        var link = await database.ArtistStudios.SingleOrDefaultAsync(l => l.StudioId == studioId && l.ArtistId == artistId, ct);
        if (link is null) return false;
        await using var tx = await database.Database.BeginTransactionAsync(ct);
        database.ArtistStudios.Remove(link); await database.SaveChangesAsync(ct);
        await RefreshArtistStudioTermsAsync(artistId, ct); await tx.CommitAsync(ct); return true;
    }
    private async Task<ILookup<Guid, StudioArtist>> LinkedArtistsAsync(Guid? studioId, CancellationToken ct)
    {
        var rows = await (from link in database.ArtistStudios.AsNoTracking()
                          join artist in database.Artists.AsNoTracking() on link.ArtistId equals artist.Id
                          where studioId == null || link.StudioId == studioId
                          orderby artist.Name, artist.Id
                          select new { link.StudioId, artist.Id, artist.Name }).ToListAsync(ct);
        return rows.ToLookup(row => row.StudioId, row => new StudioArtist(row.Id, row.Name));
    }
    private static StudioDetails Details(Guid id, string name, IEnumerable<StudioArtist> artists)
    {
        var linked = artists.ToArray();
        return new(id, name, linked.Select(a => a.Id).Order().ToArray(), linked);
    }
    private async Task RefreshStudioTermsAsync(Guid id, CancellationToken ct)
    {
        var artistIds = await database.ArtistStudios.Where(l => l.StudioId == id).Select(l => l.ArtistId).ToArrayAsync(ct);
        foreach (var artistId in artistIds) await RefreshArtistStudioTermsAsync(artistId, ct);
    }
    private async Task RefreshArtistStudioTermsAsync(Guid id, CancellationToken ct)
    {
        await database.SearchTerms.Where(t => t.ArtistId == id && t.Category == "studio").ExecuteDeleteAsync(ct);
        var names = await (from link in database.ArtistStudios.AsNoTracking()
                           join studio in database.Studios.AsNoTracking() on link.StudioId equals studio.Id
                           where link.ArtistId == id
                           select studio.Name).ToArrayAsync(ct);
        var terms = names.Select(name => (Value: name, Normalized: SearchText.Normalize(name))).Where(v => v.Normalized.Length > 0)
            .DistinctBy(v => v.Normalized).Select(v => new SearchTerm { ArtistId = id, Category = "studio", Value = v.Value, Normalized = v.Normalized });
        database.SearchTerms.AddRange(terms); await database.SaveChangesAsync(ct);
    }
}
