using InkLink.Catalog.Application.Accounts;
using InkLink.Catalog.Application.Queries;
using InkLink.Catalog.Domain;

namespace InkLink.Catalog.Application.Studios;

public sealed record StudioInput(string? Name);
public sealed record StudioArtist(Guid Id, string Name);
/// <summary>ArtistIds é mantido por compatibilidade; Artists acrescenta o nome para o painel Admin.</summary>
public sealed record StudioDetails(Guid Id, string Name, IReadOnlyList<Guid> ArtistIds, IReadOnlyList<StudioArtist> Artists);
public interface IStudioAdministrationStore
{
    Task<IReadOnlyList<StudioDetails>> ListAsync(CancellationToken cancellationToken);
    Task<StudioDetails> CreateAsync(Studio studio, CancellationToken cancellationToken);
    Task<StudioDetails?> RenameAsync(Guid studioId, string name, CancellationToken cancellationToken);
    Task<bool> AssociateAsync(Guid studioId, Guid artistId, CancellationToken cancellationToken);
    Task<bool> DisassociateAsync(Guid studioId, Guid artistId, CancellationToken cancellationToken);
}
public sealed class ManageStudios(ICurrentCatalogAccount current, IStudioAdministrationStore store)
{
    public Task<IReadOnlyList<StudioDetails>> ListAsync(CancellationToken ct) { _ = AccountAccess.Require(current, admin: true); return store.ListAsync(ct); }
    public Task<StudioDetails> CreateAsync(StudioInput input, CancellationToken ct) { _ = AccountAccess.Require(current, admin: true); return store.CreateAsync(Studio.Create(input.Name), ct); }
    public async Task<StudioDetails> RenameAsync(Guid id, StudioInput input, CancellationToken ct)
    {
        _ = AccountAccess.Require(current, admin: true);
        return await store.RenameAsync(id, Studio.Create(input.Name).Name, ct) ?? throw new CatalogFailure(CatalogError.NotFound, "catalog.studio_not_found");
    }
    public async Task AssociateAsync(Guid studioId, Guid artistId, CancellationToken ct)
    {
        _ = AccountAccess.Require(current, admin: true);
        if (!await store.AssociateAsync(studioId, artistId, ct)) throw new CatalogFailure(CatalogError.NotFound, "catalog.studio_or_artist_not_found");
    }
    public async Task DisassociateAsync(Guid studioId, Guid artistId, CancellationToken ct)
    {
        _ = AccountAccess.Require(current, admin: true);
        if (!await store.DisassociateAsync(studioId, artistId, ct)) throw new CatalogFailure(CatalogError.NotFound, "catalog.studio_or_association_not_found");
    }
}
