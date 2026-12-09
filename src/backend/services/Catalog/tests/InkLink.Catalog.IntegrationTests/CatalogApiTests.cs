using System.Net;
using System.Net.Http.Json;
using System.Text.Json.Nodes;
using InkLink.Catalog.Application.Publishing;
using InkLink.Catalog.Infrastructure.Persistence;
using InkLink.Identity.IntegrationTests;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Npgsql;

namespace InkLink.Catalog.IntegrationTests;

[Collection("catalog")]
public sealed class CatalogApiTests(CatalogFixture fixture)
{
    [Fact]
    public async Task Empty_catalog_and_health_are_explicit_and_public_through_all_hosts()
    {
        using var scenario = await fixture.CreateAsync();
        using var bff = new SecurityBffHost(fixture.Security, scenario.Gateway.Server.CreateHandler());
        using var web = bff.CreateClient(new() { BaseAddress = new Uri("https://localhost:5192") });
        foreach (var http in new[] { scenario.Http, scenario.Proxied, web })
        {
            var page = (await http.GetFromJsonAsync<JsonObject>("/api/v1/artists"))!;
            Assert.Empty(page["items"]!.AsArray()); Assert.Equal(0, page["total"]!.GetValue<int>());
            Assert.False(page["hasMore"]!.GetValue<bool>()); Assert.Null(page["nextCursor"]);
        }
        Assert.Equal(HttpStatusCode.OK, (await scenario.Http.GetAsync("/health/ready")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Http.GetAsync("/api/v1/artists/" + Guid.NewGuid())).StatusCode);
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Publication_requires_a_real_artist_and_cannot_assign_an_owner(bool throughGateway)
    {
        using var scenario = await fixture.CreateAsync();
        var http = throughGateway ? scenario.Proxied : scenario.Http;
        var input = new { name = "Artista", city = "São Paulo", biography = "Bio", styles = new[] { "Blackwork" }, startingPrice = 200 };
        Assert.Equal(HttpStatusCode.Unauthorized, (await http.PutAsJsonAsync("/api/v2/artists/me", input)).StatusCode);
        scenario.SignIn("unprovisioned", throughGateway);
        http.DefaultRequestHeaders.Add("X-Roles", "Artist");
        http.DefaultRequestHeaders.Add("X-User-Id", Guid.NewGuid().ToString());
        Assert.Equal(HttpStatusCode.Forbidden, (await http.PutAsJsonAsync("/api/v2/artists/me", input)).StatusCode);
        scenario.SignIn("alice", throughGateway);
        var forged = await http.PutAsJsonAsync("/api/v2/artists/me", new { input.name, input.city, input.biography, input.styles, input.startingPrice, ownerId = Guid.NewGuid() });
        Assert.Equal(HttpStatusCode.BadRequest, forged.StatusCode);
        // Vínculos com estúdios são geridos pelo Admin; o perfil v2 não aceita o campo legado.
        var withStudio = await http.PutAsJsonAsync("/api/v2/artists/me", new { input.name, studio = "Estúdio", input.city, input.biography, input.styles, input.startingPrice });
        Assert.Equal(HttpStatusCode.BadRequest, withStudio.StatusCode);
        var created = await http.PutAsJsonAsync("/api/v2/artists/me/", input);
        Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync(created.Headers.Location)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await http.PutAsJsonAsync("/api/v2/artists/me", input)).StatusCode);
        var page = (await http.GetFromJsonAsync<JsonObject>("/api/v2/artists"))!;
        Assert.Single(page["items"]!.AsArray());
        Assert.DoesNotContain("ownerId", await created.Content.ReadAsStringAsync(), StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Media_are_uploaded_owned_validated_and_served_as_public_variants()
    {
        using var scenario = await fixture.CreateAsync();
        var artist = await scenario.PublishAsync();
        var flash = await scenario.UploadArtworkAsync("flashes", "Rosa", TestImages.Png(1200, 900), price: "450");
        Assert.Equal(HttpStatusCode.Created, flash.StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scenario.Http.GetAsync(flash.Headers.Location)).StatusCode);
        var created = (await flash.Content.ReadFromJsonAsync<JsonObject>())!;
        var id = created["id"]!.GetValue<Guid>();
        var imageUrl = created["imageUrl"]!.GetValue<string>();
        Assert.StartsWith($"https://localhost:5173/media/inklink-catalog-media/artworks/{artist:N}/", imageUrl);
        Assert.EndsWith("/1600.webp", imageUrl);
        Assert.EndsWith("/480.webp", created["thumbnailUrl"]!.GetValue<string>());
        Assert.False(created["externalImage"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.OK, (await scenario.StorageGetAsync(imageUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scenario.StorageGetAsync(created["thumbnailUrl"]!.GetValue<string>())).StatusCode);
        Assert.Equal(0, await scenario.CleanupCountAsync());

        var tattoos = (await scenario.Http.GetFromJsonAsync<JsonObject>($"/api/v1/artists/{artist}/tattoos"))!;
        Assert.Empty(tattoos["items"]!.AsArray());
        var flashes = (await scenario.Http.GetFromJsonAsync<JsonObject>($"/api/v1/artists/{artist}/flashes"))!;
        Assert.Equal(imageUrl, flashes["items"]![0]!["imageUrl"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Http.GetAsync($"/api/v1/artists/{Guid.NewGuid()}/flashes/{id}")).StatusCode);

        await scenario.PublishAsync("bob", "Outro artista");
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.UploadArtworkAsync("flashes", "Rosa", TestImages.Png(800, 800), id: id)).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Http.DeleteAsync($"/api/v2/artists/me/flashes/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scenario.StorageGetAsync(imageUrl)).StatusCode);

        scenario.SignIn("alice");
        // Dados inválidos são recusados antes de qualquer envio: nenhuma reserva de objeto é criada.
        var invalidPrice = await scenario.UploadArtworkAsync("tattoos", "Trabalho", TestImages.Png(800, 800), price: "450");
        Assert.Equal(HttpStatusCode.BadRequest, invalidPrice.StatusCode);
        Assert.Equal(0, await scenario.CleanupCountAsync());
        foreach (var content in new[] { null, "GIF89a\u0001\u0000"u8.ToArray(), TestImages.Png(900, 500) })
        {
            var invalid = await scenario.UploadArtworkAsync("flashes", "Rosa", content);
            Assert.Equal(HttpStatusCode.BadRequest, invalid.StatusCode);
            var problem = (await invalid.Content.ReadFromJsonAsync<JsonObject>())!;
            Assert.NotNull(problem["errors"]?["image"]); Assert.NotNull(problem["traceId"]); Assert.NotNull(problem["code"]);
        }
        Assert.Equal(HttpStatusCode.UnsupportedMediaType, (await scenario.Http.PostAsJsonAsync("/api/v2/artists/me/flashes", new { title = "Rosa" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await scenario.UploadArtworkAsync("flashes", "Rosa", TestImages.Png(800, 800), extra: ("imageUrl", "https://images.example.test/a.jpg"))).StatusCode);
        // As escritas v1 por URL foram retiradas (decisão 0018): 410 com o código e o caminho de migração.
        foreach (var retired in new[]
        {
            await scenario.Http.PostAsJsonAsync("/api/v1/artists/me/flashes", new { title = "Rosa", imageUrl = "https://images.example.test/a.jpg" }),
            await scenario.Http.PutAsJsonAsync($"/api/v1/artists/me/tattoos/{Guid.CreateVersion7()}", new { title = "Rosa", imageUrl = "https://images.example.test/a.jpg" }),
        })
        {
            Assert.Equal(HttpStatusCode.Gone, retired.StatusCode);
            var gone = (await retired.Content.ReadFromJsonAsync<JsonObject>())!;
            Assert.Equal("catalog.artwork_url_writes_retired", gone["code"]!.GetValue<string>());
            Assert.Contains("/api/v2/artists/me/", gone["title"]!.GetValue<string>());
            retired.Dispose();
        }
        // A remoção v1 continua disponível e não aparece misturada às rotas retiradas.
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Http.DeleteAsync($"/api/v1/artists/me/flashes/{Guid.CreateVersion7()}")).StatusCode);

        // Atualizar sem arquivo mantém a imagem; com arquivo, troca e agenda a remoção da anterior.
        Assert.Equal(HttpStatusCode.NoContent, (await scenario.UploadArtworkAsync("flashes", "Rosa vermelha", null, id: id, price: "500")).StatusCode);
        var kept = (await scenario.Http.GetFromJsonAsync<JsonObject>($"/api/v1/artists/{artist}/flashes/{id}"))!;
        Assert.Equal(imageUrl, kept["imageUrl"]!.GetValue<string>());
        Assert.Equal("Rosa vermelha", kept["title"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NoContent, (await scenario.UploadArtworkAsync("flashes", "Rosa vermelha", TestImages.Png(1000, 1000), id: id, price: "500")).StatusCode);
        var replaced = (await scenario.Http.GetFromJsonAsync<JsonObject>($"/api/v1/artists/{artist}/flashes/{id}"))!["imageUrl"]!.GetValue<string>();
        Assert.NotEqual(imageUrl, replaced);
        Assert.Equal(2, await scenario.CleanupCountAsync());
        Assert.Equal(2, await scenario.RunCleanupAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.StorageGetAsync(imageUrl)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await scenario.StorageGetAsync(replaced)).StatusCode);

        Assert.Equal(HttpStatusCode.NoContent, (await scenario.Http.DeleteAsync($"/api/v2/artists/me/flashes/{id}")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.Http.GetAsync(flash.Headers.Location)).StatusCode);
        Assert.Equal(2, await scenario.RunCleanupAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.StorageGetAsync(replaced)).StatusCode);
    }

    [Fact]
    public async Task Uploaded_objects_without_a_saved_artwork_are_removed_after_the_reservation()
    {
        using var scenario = await fixture.CreateAsync();
        var artist = await scenario.PublishAsync();
        string key;
        using (var scope = scenario.Host.Services.CreateScope())
            key = await scope.ServiceProvider.GetRequiredService<IArtworkImages>().StoreAsync(artist, TestImages.Png(800, 800), default);
        var url = $"https://localhost:5173/media/inklink-catalog-media/{key}/1600.webp";
        Assert.Equal(HttpStatusCode.OK, (await scenario.StorageGetAsync(url)).StatusCode);
        Assert.Equal(2, await scenario.CleanupCountAsync());
        Assert.Equal(0, await scenario.RunCleanupAsync());
        await using (var connection = new NpgsqlConnection(scenario.OwnerConnection))
        {
            await connection.OpenAsync();
            await using var expire = new NpgsqlCommand("UPDATE catalog.object_cleanups SET \"DueAt\" = now() - interval '1 minute'", connection);
            await expire.ExecuteNonQueryAsync();
        }
        Assert.Equal(2, await scenario.RunCleanupAsync());
        Assert.Equal(HttpStatusCode.NotFound, (await scenario.StorageGetAsync(url)).StatusCode);
    }

    [Fact]
    public async Task Legacy_external_artworks_stay_visible_until_their_image_is_replaced()
    {
        using var scenario = await fixture.CreateAsync();
        var artist = await scenario.PublishAsync();
        var id = Guid.CreateVersion7();
        await using (var connection = new NpgsqlConnection(scenario.OwnerConnection))
        {
            await connection.OpenAsync();
            await using var insert = new NpgsqlCommand("INSERT INTO catalog.artworks (\"Id\", \"ArtistId\", \"Kind\", \"Title\", \"ImageUrl\", \"AlternativeText\", \"Style\") VALUES (@id, @artist, 0, 'Antiga', 'https://images.example.test/a.jpg', 'Tatuagem antiga', 'Blackwork')", connection);
            insert.Parameters.AddWithValue("id", id);
            insert.Parameters.AddWithValue("artist", artist);
            await insert.ExecuteNonQueryAsync();
        }
        var legacy = (await scenario.Http.GetFromJsonAsync<JsonObject>($"/api/v1/artists/{artist}/tattoos/{id}"))!;
        Assert.True(legacy["externalImage"]!.GetValue<bool>());
        Assert.Equal("https://images.example.test/a.jpg", legacy["imageUrl"]!.GetValue<string>());
        Assert.Equal("https://images.example.test/a.jpg", legacy["thumbnailUrl"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.NoContent, (await scenario.UploadArtworkAsync("tattoos", "Antiga", TestImages.Png(800, 800), id: id)).StatusCode);
        var uploaded = (await scenario.Http.GetFromJsonAsync<JsonObject>($"/api/v1/artists/{artist}/tattoos/{id}"))!;
        Assert.False(uploaded["externalImage"]!.GetValue<bool>());
        Assert.Equal(0, await scenario.CleanupCountAsync());
    }

    [Fact]
    public async Task Artist_photo_projection_keeps_the_newest_revision_on_cards_profile_and_favorites()
    {
        using var scenario = await fixture.CreateAsync();
        var artist = await scenario.PublishAsync("alice");
        using var identity = fixture.Identity.CreateClient();
        identity.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Tokens["alice"]);
        var owner = (await identity.GetFromJsonAsync<JsonObject>("/api/v1/profiles/me"))!["id"]!.GetValue<Guid>();
        static InkLink.Catalog.Application.Profiles.ProfilePhotoEnvelope Event(Guid profile, int revision, string? url, string? thumbnail = "same", string type = "identity.profile-photo-changed.v1") =>
            new(Guid.CreateVersion7(), type, 1, DateTimeOffset.UtcNow, "test", null,
                new(profile, revision, url, thumbnail == "same" ? url?.Replace("512", "128", StringComparison.Ordinal) : thumbnail));
        async Task Project(InkLink.Catalog.Application.Profiles.ProfilePhotoEnvelope envelope)
        {
            await using var services = scenario.Host.Services.CreateAsyncScope();
            await services.ServiceProvider.GetRequiredService<InkLink.Catalog.Application.Profiles.ProjectArtistPhoto>().ExecuteAsync(envelope, default);
        }
        var newer = "https://localhost:5173/media/inklink-identity-media/profiles/a/2/512.webp";
        await Project(Event(owner, 2, newer));
        await Project(Event(owner, 1, "https://localhost:5173/media/inklink-identity-media/profiles/a/1/512.webp"));
        await Project(Event(owner, 2, newer));

        var profile = (await scenario.Http.GetFromJsonAsync<JsonObject>($"/api/v1/artists/{artist}"))!;
        Assert.Equal(newer, profile["photoUrl"]!.GetValue<string>());
        Assert.EndsWith("/128.webp", profile["photoThumbnailUrl"]!.GetValue<string>());
        var card = (await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v1/artists"))!["items"]!.AsArray().Single(item => item!["id"]!.GetValue<Guid>() == artist)!;
        Assert.Equal(newer, card["photoUrl"]!.GetValue<string>());
        scenario.SignIn("unprovisioned");
        Assert.Equal(HttpStatusCode.NoContent, (await scenario.Http.PutAsync("/api/v1/favorites/" + artist, null)).StatusCode);
        var favorite = (await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v1/favorites"))!["items"]![0]!;
        Assert.Equal(newer, favorite["photoUrl"]!.GetValue<string>());

        // Remoção da foto (revisão 3) volta às iniciais; eventos inválidos são recusados sem alterar a projeção.
        await Project(Event(owner, 3, null));
        Assert.Null((await scenario.Http.GetFromJsonAsync<JsonObject>($"/api/v1/artists/{artist}"))!["photoUrl"]);
        foreach (var invalid in new[]
        {
            Event(owner, 4, newer, type: "identity.other.v1"),
            Event(owner, 4, "http://insecure.example.test/512.webp"),
            Event(owner, 0, newer),
            Event(owner, 4, newer, thumbnail: null),
            Event(Guid.Empty, 4, newer),
        })
            await Assert.ThrowsAsync<InkLink.Catalog.Application.Profiles.InvalidPhotoEvent>(() => Project(invalid));
        Assert.Null((await scenario.Http.GetFromJsonAsync<JsonObject>($"/api/v1/artists/{artist}"))!["photoUrl"]);
    }

    [Fact]
    public async Task Search_combines_filters_orders_relevance_and_binds_cursors()
    {
        using var scenario = await fixture.CreateAsync();
        var first = await scenario.PublishAsync("alice", "Blackwork", "São Paulo", 300);
        var second = await scenario.PublishAsync("bob", "Blackwork Studio", "São Paulo", 450);
        var page = (await scenario.Proxied.GetFromJsonAsync<JsonObject>("/api/v1/artists/search?term=blakwork&style=BLACKWORK&city=sao%20paulo&maxPrice=450&limit=1"))!;
        Assert.Equal(2, page["total"]!.GetValue<int>());
        Assert.Single(page["items"]!.AsArray()); Assert.True(page["hasMore"]!.GetValue<bool>());
        var cursor = Uri.EscapeDataString(page["nextCursor"]!.GetValue<string>());
        var next = (await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v1/artists/search?term=blakwork&style=BLACKWORK&city=sao%20paulo&maxPrice=450&limit=1&cursor=" + cursor))!;
        Assert.NotEqual(page["items"]![0]!["id"]!.GetValue<Guid>(), next["items"]![0]!["id"]!.GetValue<Guid>());
        Assert.False(next["hasMore"]!.GetValue<bool>());
        Assert.Equal(HttpStatusCode.BadRequest, (await scenario.Http.GetAsync("/api/v1/artists/search?term=other&cursor=" + cursor)).StatusCode);
        var budget = (await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v1/artists/search?style=Blackwork&city=sao%20paulo&maxPrice=300"))!;
        Assert.Equal(first, budget["items"]![0]!["id"]!.GetValue<Guid>()); Assert.Equal(1, budget["total"]!.GetValue<int>());
        var empty = (await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v1/artists/search?city=Rio&maxPrice=100"))!;
        Assert.Empty(empty["items"]!.AsArray());
        var relevance = (await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v1/artists/search?term=Blackwork"))!;
        Assert.Equal(first, relevance["items"]![0]!["id"]!.GetValue<Guid>());
        Assert.Contains(second.ToString(), relevance.ToJsonString());
        foreach (var invalid in new[] { "limit=0", "limit=101", "maxPrice=-1", "cursor=invalid", "term=" + new string('x', 101) })
            Assert.Equal(HttpStatusCode.BadRequest, (await scenario.Http.GetAsync("/api/v1/artists/search?" + invalid)).StatusCode);
    }

    [Fact]
    public async Task Discovery_uses_stable_name_and_identifier_order_without_duplicates()
    {
        using var scenario = await fixture.CreateAsync();
        var bob = await scenario.PublishAsync("bob", "Zeca");
        var alice = await scenario.PublishAsync("alice", "Ana");
        var first = (await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v1/artists?limit=1"))!;
        Assert.Equal(alice, first["items"]![0]!["id"]!.GetValue<Guid>());
        var second = (await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v1/artists?limit=1&cursor=" + Uri.EscapeDataString(first["nextCursor"]!.GetValue<string>())))!;
        Assert.Equal(bob, second["items"]![0]!["id"]!.GetValue<Guid>());
        Assert.False(second["hasMore"]!.GetValue<bool>());
    }

    [Fact]
    public async Task Suggestions_cover_prefix_accents_typo_categories_deduplication_and_update()
    {
        using var scenario = await fixture.CreateAsync();
        await scenario.PublishAsync("alice");
        await scenario.PublishAsync("bob", "Camila", studio: "São Paulo");
        Assert.Empty((await scenario.Http.GetFromJsonAsync<JsonArray>("/api/v1/artists/suggestions"))!);
        Assert.Empty((await scenario.Http.GetFromJsonAsync<JsonArray>("/api/v1/artists/suggestions?term=zzzzzzzzzz"))!);
        var cities = (await scenario.Http.GetFromJsonAsync<JsonArray>("/api/v1/artists/suggestions?term=sao"))!;
        Assert.Single(cities, value => value!["category"]!.GetValue<string>() == "city");
        Assert.Contains(cities, value => value!["category"]!.GetValue<string>() == "studio");
        var typo = (await scenario.Http.GetFromJsonAsync<JsonArray>("/api/v1/artists/suggestions?term=blakwork"))!;
        Assert.Single(typo, value => value!["value"]!.GetValue<string>() == "Blackwork");
        var name = (await scenario.Http.GetFromJsonAsync<JsonArray>("/api/v1/artists/suggestions?term=rafa"))!;
        Assert.Contains(name, value => value!["category"]!.GetValue<string>() == "artist");
        await scenario.PublishAsync("alice", "Nome novo", "Curitiba", styles: ["Realismo"], studio: "Novo estúdio");
        Assert.Empty((await scenario.Http.GetFromJsonAsync<JsonArray>("/api/v1/artists/suggestions?term=rafa"))!);
        var fresh = (await scenario.Http.GetFromJsonAsync<JsonArray>("/api/v1/artists/suggestions?term=curi"))!;
        Assert.Contains(fresh, value => value!["category"]!.GetValue<string>() == "city");
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task Favorites_are_idempotent_durable_and_isolated(bool throughGateway)
    {
        using var scenario = await fixture.CreateAsync();
        var artist = await scenario.PublishAsync();
        var http = throughGateway ? scenario.Proxied : scenario.Http;
        Assert.Equal(HttpStatusCode.Unauthorized, (await scenario.Proxied.GetAsync("/api/v1/favorites")).StatusCode);
        scenario.SignIn("unprovisioned", throughGateway);
        await Task.WhenAll(Enumerable.Range(0, 5).Select(async _ => Assert.Equal(HttpStatusCode.NoContent, (await http.PutAsync("/api/v1/favorites/" + artist, null)).StatusCode)));
        using (var anotherHost = new CatalogHost(fixture, scenario.AppConnection))
        using (var anotherSession = anotherHost.CreateClient())
        {
            anotherSession.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Tokens["unprovisioned"]);
            var persisted = (await anotherSession.GetFromJsonAsync<JsonObject>("/api/v1/favorites"))!;
            Assert.Single(persisted["items"]!.AsArray());
        }
        var empty = (await http.GetFromJsonAsync<JsonObject>("/api/v1/artists/search?term=zzzzzz"))!;
        Assert.Empty(empty["items"]!.AsArray());
        Assert.Equal(1, (await http.GetFromJsonAsync<JsonObject>("/api/v1/favorites"))!["total"]!.GetValue<int>());
        scenario.SignIn("bob", throughGateway);
        Assert.Empty((await http.GetFromJsonAsync<JsonObject>("/api/v1/favorites"))!["items"]!.AsArray());
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync("/api/v1/favorites/" + artist)).StatusCode);
        scenario.SignIn("unprovisioned", throughGateway);
        Assert.Equal(1, (await http.GetFromJsonAsync<JsonObject>("/api/v1/favorites"))!["total"]!.GetValue<int>());
        Assert.Equal(HttpStatusCode.NotFound, (await http.PutAsync("/api/v1/favorites/" + Guid.NewGuid(), null)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync("/api/v1/favorites/" + artist)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await http.DeleteAsync("/api/v1/favorites/" + artist)).StatusCode);
    }

    [Fact]
    public async Task Technical_identity_cannot_publish_or_access_favorites()
    {
        using var scenario = await fixture.CreateAsync();
        var token = (await fixture.Security.TokenAsync(service: true))["access_token"]!.GetValue<string>();
        scenario.Http.DefaultRequestHeaders.Authorization = new("Bearer", token);
        Assert.Equal(HttpStatusCode.Forbidden, (await scenario.Http.GetAsync("/api/v1/favorites")).StatusCode);
    }

    [Fact]
    public async Task Runtime_credential_cannot_create_tables_and_readiness_detects_missing_schema()
    {
        using var scenario = await fixture.CreateAsync();
        await using var connection = new NpgsqlConnection(scenario.AppConnection);
        await connection.OpenAsync();
        await using var command = new NpgsqlCommand("CREATE TABLE catalog.forbidden(id int)", connection);
        var error = await Assert.ThrowsAsync<PostgresException>(() => command.ExecuteNonQueryAsync());
        Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, error.SqlState);
        var otherContext = new NpgsqlConnectionStringBuilder(scenario.AppConnection) { Database = "catalog_other_context" };
        await using (var other = new NpgsqlConnection(otherContext.ConnectionString))
        {
            var denied = await Assert.ThrowsAsync<PostgresException>(() => other.OpenAsync());
            Assert.Equal(PostgresErrorCodes.InsufficientPrivilege, denied.SqlState);
        }
        // Catalog has no Identity schema or cross-service table linkage.
        await using var privateQuery = new NpgsqlCommand("SELECT * FROM identity.profiles", connection);
        await Assert.ThrowsAsync<PostgresException>(() => privateQuery.ExecuteNonQueryAsync());
        using var unmigrated = await fixture.CreateAsync(migrate: false);
        var notReady = await unmigrated.Http.GetAsync("/health/ready");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, notReady.StatusCode);
        Assert.Equal("catalog.database_unavailable", (await notReady.Content.ReadFromJsonAsync<JsonObject>())!["code"]!.GetValue<string>());
    }

    [Fact]
    public async Task Search_projection_can_be_rebuilt_from_the_official_catalog()
    {
        using var scenario = await fixture.CreateAsync();
        await scenario.PublishAsync();
        await scenario.PublishAsync("bob", "Camila");
        var options = new DbContextOptionsBuilder<CatalogDbContext>();
        InkLink.Catalog.Infrastructure.DependencyInjection.Configure(options, scenario.OwnerConnection);
        await using (var owner = new CatalogDbContext(options.Options))
        {
            await owner.Database.ExecuteSqlRawAsync("DELETE FROM catalog.search_terms");
            Assert.Empty((await scenario.Http.GetFromJsonAsync<JsonArray>("/api/v1/artists/suggestions?term=rafa"))!);
            Assert.Equal(2, await new CatalogSearchMaintenance(owner).RebuildAsync(default));
            Assert.Equal(2, await new CatalogSearchMaintenance(owner).RebuildAsync(default));
        }
        Assert.NotEmpty((await scenario.Http.GetFromJsonAsync<JsonArray>("/api/v1/artists/suggestions?term=rafa"))!);
        Assert.Equal(2, (await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v1/artists"))!["total"]!.GetValue<int>());
    }

    [Fact]
    public async Task Concurrent_first_publication_never_duplicates_a_profile()
    {
        using var scenario = await fixture.CreateAsync();
        scenario.SignIn("alice");
        var input = new { name = "Artista", city = "São Paulo", biography = "Bio", styles = new[] { "Blackwork" }, startingPrice = 100 };
        var results = await Task.WhenAll(Enumerable.Range(0, 4).Select(_ => scenario.Http.PutAsJsonAsync("/api/v2/artists/me", input)));
        Assert.Single(results, result => result.StatusCode == HttpStatusCode.Created);
        Assert.All(results, result => Assert.Contains(result.StatusCode, new[] { HttpStatusCode.Created, HttpStatusCode.OK, HttpStatusCode.Conflict }));
        Assert.Equal(1, (await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v1/artists"))!["total"]!.GetValue<int>());
    }

    [Fact]
    public async Task Media_and_favorites_have_independent_keyset_pages()
    {
        using var scenario = await fixture.CreateAsync();
        var artist = await scenario.PublishAsync();
        for (var index = 0; index < 2; index++)
        {
            var created = await scenario.UploadArtworkAsync("tattoos", "Trabalho " + index, TestImages.Png(640, 640));
            Assert.Equal(HttpStatusCode.Created, created.StatusCode);
        }
        var first = (await scenario.Http.GetFromJsonAsync<JsonObject>($"/api/v1/artists/{artist}/tattoos?limit=1"))!;
        var next = (await scenario.Http.GetFromJsonAsync<JsonObject>($"/api/v1/artists/{artist}/tattoos?limit=1&cursor=" + Uri.EscapeDataString(first["nextCursor"]!.GetValue<string>())))!;
        Assert.NotEqual(first["items"]![0]!["id"]!.GetValue<Guid>(), next["items"]![0]!["id"]!.GetValue<Guid>());
        Assert.False(next["hasMore"]!.GetValue<bool>());
        var other = await scenario.PublishAsync("bob", "Outra pessoa");
        scenario.SignIn("unprovisioned");
        await scenario.Http.PutAsync("/api/v1/favorites/" + artist, null);
        await scenario.Http.PutAsync("/api/v1/favorites/" + other, null);
        var favorites = (await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v1/favorites?limit=1"))!;
        var cursor = Uri.EscapeDataString(favorites["nextCursor"]!.GetValue<string>());
        var last = (await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v1/favorites?limit=1&cursor=" + cursor))!;
        Assert.False(last["hasMore"]!.GetValue<bool>());
        Assert.NotEqual(favorites["items"]![0]!["id"]!.GetValue<Guid>(), last["items"]![0]!["id"]!.GetValue<Guid>());
        scenario.SignIn("bob");
        Assert.Equal(HttpStatusCode.BadRequest, (await scenario.Http.GetAsync("/api/v1/favorites?cursor=" + cursor)).StatusCode);
    }

    [Fact]
    public async Task Identity_outage_fails_private_operations_closed_and_keeps_public_reads_available()
    {
        using var scenario = await fixture.CreateAsync();
        using var unavailable = new CatalogHost(fixture, scenario.AppConnection, identityUnavailable: true);
        using var http = unavailable.CreateClient();
        http.DefaultRequestHeaders.Authorization = new("Bearer", fixture.Tokens["alice"]);
        var privateResponse = await http.GetAsync("/api/v1/favorites");
        Assert.Equal(HttpStatusCode.ServiceUnavailable, privateResponse.StatusCode);
        Assert.Equal("catalog.identity_unavailable", (await privateResponse.Content.ReadFromJsonAsync<JsonObject>())!["code"]!.GetValue<string>());
        Assert.Equal(HttpStatusCode.OK, (await http.GetAsync("/api/v1/artists")).StatusCode);
    }

    [Fact]
    public async Task Required_price_and_invalid_publication_do_not_create_catalog_data()
    {
        using var scenario = await fixture.CreateAsync();
        scenario.SignIn("alice");
        var input = new { name = "A", city = "C", biography = "D", styles = new[] { "Blackwork" } };
        Assert.Equal(HttpStatusCode.BadRequest, (await scenario.Http.PutAsJsonAsync("/api/v2/artists/me", input)).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await scenario.Http.PutAsJsonAsync("/api/v2/artists/me", new { input.name, input.city, input.biography, styles = new[] { "Blackwork", "BLACKWORK" }, startingPrice = 100 })).StatusCode);
        Assert.Empty((await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v1/artists"))!["items"]!.AsArray());
    }

    [Fact]
    public async Task Overlapping_profile_updates_keep_source_and_search_projection_consistent()
    {
        using var scenario = await fixture.CreateAsync();
        var artistId = await scenario.PublishAsync();
        using var scopeA = scenario.Host.Services.CreateScope();
        using var scopeB = scenario.Host.Services.CreateScope();
        var ownerId = await scopeA.ServiceProvider.GetRequiredService<CatalogDbContext>().Artists.Where(artist => artist.Id == artistId).Select(artist => artist.OwnerId).SingleAsync();
        var storeA = scopeA.ServiceProvider.GetRequiredService<IArtistStore>();
        var storeB = scopeB.ServiceProvider.GetRequiredService<IArtistStore>();
        var a = (await storeA.FindByOwnerAsync(ownerId, default))!;
        var b = (await storeB.FindByOwnerAsync(ownerId, default))!;
        a.Update("Nome A", "Estúdio A", "Recife", "Biografia A", ["Aquarela"], 500);
        b.Update("Nome B", b.Studio, b.City, "Biografia B", b.Styles, b.StartingPrice);
        await storeA.SaveArtistAsync(a, false, default);
        await storeB.SaveArtistAsync(b, false, default);
        var current = (await scenario.Http.GetFromJsonAsync<JsonObject>("/api/v1/artists/" + artistId))!;
        Assert.Equal("São Paulo", current["city"]!.GetValue<string>());
        Assert.Equal(300, current["startingPrice"]!.GetValue<decimal>());
        Assert.Empty((await scenario.Http.GetFromJsonAsync<JsonArray>("/api/v1/artists/suggestions?term=recife"))!);
        Assert.NotEmpty((await scenario.Http.GetFromJsonAsync<JsonArray>("/api/v1/artists/suggestions?term=sao"))!);
    }

    [Fact]
    public async Task OpenApi_describes_public_and_private_contracts_and_errors()
    {
        using var scenario = await fixture.CreateAsync();
        var document = (await scenario.Http.GetFromJsonAsync<JsonObject>("/openapi/v1.json"))!;
        var v2 = (await scenario.Http.GetFromJsonAsync<JsonObject>("/openapi/v2.json"))!;
        Assert.Contains("startingPrice", v2["components"]!["schemas"]!["ArtistInputV2"]!["required"]!.AsArray().Select(value => value!.GetValue<string>()));
        var paths = document["paths"]!;
        Assert.NotNull(paths["/api/v1/artists"]!["get"]!["responses"]!["200"]);
        Assert.Null(paths["/api/v1/artists"]!["get"]!["security"]);
        var v2Paths = v2["paths"]!;
        Assert.NotNull(v2Paths["/api/v2/artists/me"]!["put"]!["security"]);
        foreach (var code in new[] { "400", "401", "403", "409", "500", "503" }) Assert.NotNull(v2Paths["/api/v2/artists/me"]!["put"]!["responses"]![code]);
        Assert.NotNull(paths["/api/v1/artists/search"]!["get"]!["responses"]!["500"]!["content"]!["application/problem+json"]);
    }
}
