using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

namespace InkLink.Catalog.Infrastructure.Persistence.Migrations;

[DbContext(typeof(CatalogDbContext))]
[Migration("20261117120010_Studios")]
public sealed class Studios : Migration
{
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.CreateTable(name: "studios", schema: "catalog", columns: table => new
        {
            Id = table.Column<Guid>(type: "uuid", nullable: false),
            Name = table.Column<string>(type: "character varying(160)", maxLength: 160, nullable: false)
        }, constraints: table => table.PrimaryKey("PK_studios", x => x.Id));
        migrationBuilder.CreateTable(name: "artist_studios", schema: "catalog", columns: table => new
        {
            StudioId = table.Column<Guid>(type: "uuid", nullable: false),
            ArtistId = table.Column<Guid>(type: "uuid", nullable: false)
        }, constraints: table =>
        {
            table.PrimaryKey("PK_artist_studios", x => new { x.StudioId, x.ArtistId });
            table.ForeignKey(name: "FK_artist_studios_studios_StudioId", column: x => x.StudioId, principalSchema: "catalog", principalTable: "studios", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
            table.ForeignKey(name: "FK_artist_studios_artists_ArtistId", column: x => x.ArtistId, principalSchema: "catalog", principalTable: "artists", principalColumn: "Id", onDelete: ReferentialAction.Cascade);
        });
        migrationBuilder.CreateIndex(name: "IX_artist_studios_ArtistId", schema: "catalog", table: "artist_studios", column: "ArtistId");
        // Each legacy artist gets its own Studio row, even when another artist has the same name.
        migrationBuilder.Sql(@"
CREATE TEMP TABLE legacy_artist_studios (artist_id uuid PRIMARY KEY, studio_id uuid NOT NULL) ON COMMIT DROP;
INSERT INTO legacy_artist_studios (artist_id, studio_id)
SELECT ""Id"",
       (lpad(to_hex((extract(epoch from clock_timestamp()) * 1000)::bigint), 12, '0') || '7'
        || substr(replace(gen_random_uuid()::text, '-', ''), 14, 3)
        || substr('89ab', floor(random() * 4)::int + 1, 1)
        || substr(replace(gen_random_uuid()::text, '-', ''), 18, 3)
        || substr(replace(gen_random_uuid()::text, '-', ''), 21, 12))::uuid
FROM catalog.artists WHERE length(btrim(""Studio"")) > 0;
INSERT INTO catalog.studios (""Id"", ""Name"")
SELECT legacy.studio_id, artist.""Studio"" FROM legacy_artist_studios legacy
JOIN catalog.artists artist ON artist.""Id"" = legacy.artist_id;
INSERT INTO catalog.artist_studios (""StudioId"", ""ArtistId"")
SELECT studio_id, artist_id FROM legacy_artist_studios;
");
    }

    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(name: "artist_studios", schema: "catalog");
        migrationBuilder.DropTable(name: "studios", schema: "catalog");
    }
}
