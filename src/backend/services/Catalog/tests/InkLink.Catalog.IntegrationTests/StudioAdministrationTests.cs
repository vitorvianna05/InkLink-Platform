using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using InkLink.Catalog.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql;

namespace InkLink.Catalog.IntegrationTests;

[Collection("catalog")]
public sealed class StudioAdministrationTests(CatalogFixture fixture)
{
    private const string Studios = "/api/v2/admin/studios";

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Studio_administration_requires_identity_admin_in_the_service(bool throughGateway)
    {
        using var scenario = await fixture.CreateAsync();
        var artistId = await scenario.PublishAsync("alice", studio: "");
        scenario.Http.DefaultRequestHeaders.Authorization = null;
        var http = throughGateway ? scenario.Proxied : scenario.Http;
        var studioId = Guid.CreateVersion7();
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.GetAsync(Studios)).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PostAsJsonAsync(Studios, new { name = "Anônimo" })).StatusCode);
        // Artist sem Admin, inclusive com cabeçalhos forjados, não administra estúdios.
        scenario.SignIn("alice", throughGateway);
        http.DefaultRequestHeaders.Add("X-Roles", "Admin");
        foreach (var response in new[]
        {
            await http.GetAsync(Studios),
            await http.PostAsJsonAsync(Studios, new { name = "Forjado" }),
            await http.PutAsJsonAsync($"{Studios}/{studioId}", new { name = "Forjado" }),
            await http.PutAsync($"{Studios}/{studioId}/artists/{artistId}", null),
            await http.DeleteAsync($"{Studios}/{studioId}/artists/{artistId}"),
        })
        {
            Assert.Equal(HttpStatusCode.Forbidden, response.StatusCode);
            Assert.Equal("catalog.admin_required", (await response.Content.ReadFromJsonAsync<JsonObject>())!["code"]!.GetValue<string>());
        }
        await using (var database = new NpgsqlConnection(scenario.OwnerConnection))
        {
            await database.OpenAsync();
            await using var count = new NpgsqlCommand("SELECT count(*) FROM catalog.studios", database);
            Assert.Equal(0L, await count.ExecuteScalarAsync());
        }
        scenario.SignIn("dana", throughGateway);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(Studios)).StatusCode);
        var created = await http.PostAsJsonAsync(Studios, new { name = "Estúdio Central" });
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        var id = (await created.Content.ReadFromJsonAsync<JsonObject>())!["id"]!.GetValue<Guid>();
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsync($"{Studios}/{id}/artists/{artistId}", null)).StatusCode);
    }

    [Fact]
    public async Task Admin_manages_duplicate_names_associations_and_validation()
    {
        using var scenario = await fixture.CreateAsync();
        var alice = await scenario.PublishAsync("alice", "Rafael Moura", studio: "");
        var bob = await scenario.PublishAsync("bob", "Camila Azevedo", studio: "");
        scenario.SignIn("dana");
        var http = scenario.Http;
        var first = await CreateAsync(http, "Estúdio Central");
        var second = await CreateAsync(http, "Estúdio Central");
        Assert.NotEqual(first, second);
        Assert.Equal(7, first.Version);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync(Studios, new { name = "  " })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await http.PostAsJsonAsync(Studios, new { name = new string('a', 161) })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.PutAsJsonAsync($"{Studios}/{Guid.CreateVersion7()}", new { name = "Outro" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.PutAsync($"{Studios}/{first}/artists/{Guid.CreateVersion7()}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.PutAsync($"{Studios}/{Guid.CreateVersion7()}/artists/{alice}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await http.DeleteAsync($"{Studios}/{first}/artists/{bob}")).StatusCode);

        // Associação é idempotente e N:N: um artista em dois estúdios, um estúdio com dois artistas.
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsync($"{Studios}/{first}/artists/{alice}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsync($"{Studios}/{first}/artists/{alice}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsync($"{Studios}/{first}/artists/{bob}", null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsync($"{Studios}/{second}/artists/{alice}", null)).StatusCode);
        var listed = (await http.GetFromJsonAsync<JsonArray>(Studios))!;
        Assert.Equal(2, listed.Count);
        Assert.Equal(new[] { alice, bob }.Order(), ArtistIds(listed, first));
        Assert.Equal(new[] { alice }, ArtistIds(listed, second));
        // O painel mostra o nome público de cada vínculo, em ordem alfabética, sem consultar o perfil.
        Assert.Equal(new[] { (bob, "Camila Azevedo"), (alice, "Rafael Moura") }, Artists(listed, first));

        var renamed = await http.PutAsJsonAsync($"{Studios}/{second}", new { name = " Ateliê Zona Sul " });
        Assert.Equal(HttpStatusCode.OK, renamed.StatusCode);
        var renamedBody = (await renamed.Content.ReadFromJsonAsync<JsonObject>())!;
        Assert.Equal("Ateliê Zona Sul", renamedBody["name"]!.GetValue<string>());
        Assert.Equal(new[] { (alice, "Rafael Moura") }, Artists(new JsonArray(renamedBody.DeepClone()), second));
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync($"{Studios}/{first}/artists/{bob}")).StatusCode);
        Assert.Equal(new[] { alice }, ArtistIds((await http.GetFromJsonAsync<JsonArray>(Studios))!, first));
    }

    [Fact]
    public async Task Public_v2_reads_and_search_follow_associations_while_v1_stays_readable()
    {
        using var scenario = await fixture.CreateAsync();
        var alice = await scenario.PublishAsync("alice", "Rafael Moura", studio: "");
        scenario.SignIn("dana");
        var central = await CreateAsync(scenario.Http, "Estúdio Central");
        var south = await CreateAsync(scenario.Http, "Zona Sul Tattoo");
        await scenario.Http.PutAsync($"{Studios}/{central}/artists/{alice}", null);
        await scenario.Http.PutAsync($"{Studios}/{south}/artists/{alice}", null);
        scenario.Http.DefaultRequestHeaders.Authorization = null;

        var profile = (await scenario.Proxied.GetFromJsonAsync<JsonObject>($"/api/v2/artists/{alice}"))!;
        Assert.Equal(new[] { "Estúdio Central", "Zona Sul Tattoo" }, StudioNames(profile).Order());
        var card = Assert.Single((await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v2/artists"))!["items"]!.AsArray())!.AsObject();
        Assert.Equal(new[] { "Estúdio Central", "Zona Sul Tattoo" }, StudioNames(card).Order());
        Assert.Single((await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v2/artists/search?term=zona%20sul%20tattoo"))!["items"]!.AsArray());
        Assert.Equal(HttpStatusCode.OK, (await scenario.Http.GetAsync($"/api/v1/artists/{alice}")).StatusCode);

        scenario.SignIn("dana");
        await scenario.Http.PutAsJsonAsync($"{Studios}/{south}", new { name = "Norte Ink" });
        await scenario.Http.DeleteAsync($"{Studios}/{central}/artists/{alice}");
        scenario.Http.DefaultRequestHeaders.Authorization = null;
        Assert.Equal(new[] { "Norte Ink" }, StudioNames((await scenario.Http.GetFromJsonAsync<JsonObject>($"/api/v2/artists/{alice}"))!));
        Assert.Empty((await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v2/artists/search?term=zona%20sul%20tattoo"))!["items"]!.AsArray());
        Assert.Empty((await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v2/artists/search?term=estudio%20central"))!["items"]!.AsArray());
        Assert.Single((await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v2/artists/search?term=norte%20ink"))!["items"]!.AsArray());

        // A escrita v1 foi retirada; o artista não grava estúdios pelo próprio perfil.
        scenario.SignIn("alice");
        var retired = await scenario.Http.PutAsJsonAsync("/api/v1/artists/me", new { name = "Rafael", studio = "Próprio", city = "São Paulo", biography = "Bio", styles = new[] { "Blackwork" }, startingPrice = 300 });
        Assert.Equal(HttpStatusCode.Gone, retired.StatusCode);
        Assert.Equal("catalog.artist_v1_write_retired", (await retired.Content.ReadFromJsonAsync<JsonObject>())!["code"]!.GetValue<string>());
        Assert.Equal(new[] { "Norte Ink" }, StudioNames((await scenario.Http.GetFromJsonAsync<JsonObject>($"/api/v2/artists/{alice}"))!));
    }

    [Fact]
    public async Task Migration_backfills_one_distinct_studio_per_legacy_profile_without_merging_names()
    {
        using var scenario = await fixture.CreateAsync(migrate: false);
        var options = new DbContextOptionsBuilder<CatalogDbContext>();
        InkLink.Catalog.Infrastructure.DependencyInjection.Configure(options, scenario.OwnerConnection);
        await using var database = new CatalogDbContext(options.Options);
        var migrator = database.GetService<IMigrator>();
        await migrator.MigrateAsync("20261104062637_ArtistPhotoProjection");

        var legacy = new (Guid Id, string Studio)[]
        {
            (Guid.CreateVersion7(), "Estúdio Central"),
            (Guid.CreateVersion7(), "Estúdio Central"),
            (Guid.CreateVersion7(), "estúdio central"),
            (Guid.CreateVersion7(), "Ateliê Linha Fina"),
            (Guid.CreateVersion7(), "   "),
            (Guid.CreateVersion7(), ""),
        };
        await using (var connection = new NpgsqlConnection(scenario.OwnerConnection))
        {
            await connection.OpenAsync();
            foreach (var (id, studio) in legacy)
            {
                await using var insert = new NpgsqlCommand("""
                    INSERT INTO catalog.artists ("Id", "OwnerId", "Name", "NormalizedName", "Studio", "City", "NormalizedCity", "Biography", "Styles", "NormalizedStyles", "StartingPrice")
                    VALUES (@id, @owner, 'Artista', 'artista', @studio, 'São Paulo', 'sao paulo', 'Bio', ARRAY['Blackwork'], ARRAY['blackwork'], 300)
                    """, connection);
                insert.Parameters.AddWithValue("id", id);
                insert.Parameters.AddWithValue("owner", Guid.CreateVersion7());
                insert.Parameters.AddWithValue("studio", studio);
                await insert.ExecuteNonQueryAsync();
            }
        }

        await database.Database.MigrateAsync();
        Assert.Empty(await database.Database.GetPendingMigrationsAsync());

        var links = await database.ArtistStudios.AsNoTracking().ToListAsync();
        var studios = await database.Studios.AsNoTracking().ToDictionaryAsync(studio => studio.Id, studio => studio.Name);
        Assert.Equal(4, studios.Count);
        Assert.Equal(4, links.Count);
        Assert.Equal(links.Count, links.Select(link => link.StudioId).Distinct().Count());
        foreach (var (id, studio) in legacy)
        {
            var artistLinks = links.Where(link => link.ArtistId == id).ToArray();
            if (string.IsNullOrWhiteSpace(studio))
            {
                Assert.Empty(artistLinks);
                continue;
            }
            Assert.Equal(studio, studios[Assert.Single(artistLinks).StudioId]);
        }
        Assert.All(studios.Keys, id => Assert.Equal(7, id.Version));
        Assert.Equal(3, studios.Values.Count(name => name.Equals("Estúdio Central", StringComparison.OrdinalIgnoreCase)));
    }

    private static async Task<Guid> CreateAsync(HttpClient http, string name)
    {
        var response = await http.PostAsJsonAsync(Studios, new { name });
        Assert.Equal(HttpStatusCode.Created, response.StatusCode);
        var body = (await response.Content.ReadFromJsonAsync<JsonObject>())!;
        var id = body["id"]!.GetValue<Guid>();
        Assert.Equal($"{Studios}/{id}", response.Headers.Location!.OriginalString);
        Assert.Empty(body["artistIds"]!.AsArray());
        Assert.Empty(body["artists"]!.AsArray());
        return id;
    }

    private static Guid[] ArtistIds(JsonArray studios, Guid studioId) =>
        studios.Single(studio => studio!["id"]!.GetValue<Guid>() == studioId)!["artistIds"]!.AsArray().Select(id => id!.GetValue<Guid>()).ToArray();

    private static (Guid Id, string Name)[] Artists(JsonArray studios, Guid studioId) =>
        studios.Single(studio => studio!["id"]!.GetValue<Guid>() == studioId)!["artists"]!.AsArray()
            .Select(artist => (artist!["id"]!.GetValue<Guid>(), artist["name"]!.GetValue<string>())).ToArray();

    private static IEnumerable<string> StudioNames(JsonObject artist) =>
        artist["studios"]!.AsArray().Select(studio => studio!["name"]!.GetValue<string>());
}
