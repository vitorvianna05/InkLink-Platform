using InkLink.Catalog.Domain;
using Microsoft.EntityFrameworkCore;

namespace InkLink.Catalog.Infrastructure.Persistence;

internal static class SearchProjection
{
    public static async Task UpdateAsync(CatalogDbContext database, Artist artist, CancellationToken cancellationToken)
    {
        var entry = database.Entry(artist);
        entry.Property("NormalizedName").CurrentValue = SearchText.Normalize(artist.Name);
        entry.Property("NormalizedCity").CurrentValue = SearchText.Normalize(artist.City);
        entry.Property("NormalizedStyles").CurrentValue = artist.Styles.Select(SearchText.Normalize).ToArray();
        var studios = await (from link in database.ArtistStudios.AsNoTracking()
                             join studio in database.Studios.AsNoTracking() on link.StudioId equals studio.Id
                             where link.ArtistId == artist.Id
                             select studio.Name).ToArrayAsync(cancellationToken);
        var terms = new[] { ("artist", artist.Name), ("city", artist.City) }
            .Concat(studios.Select(name => ("studio", name)))
            .Concat(artist.Styles.Select(style => ("style", style)))
            .Select(term => (term.Item1, term.Item2, Normalized: SearchText.Normalize(term.Item2)))
            .Where(term => term.Normalized.Length > 0)
            .DistinctBy(term => (term.Item1, term.Normalized));
        database.SearchTerms.AddRange(terms.Select(term => new SearchTerm { ArtistId = artist.Id, Category = term.Item1, Value = term.Item2, Normalized = term.Normalized }));
    }
}
