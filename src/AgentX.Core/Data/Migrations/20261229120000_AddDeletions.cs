using AgentX.Core.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentX.Core.Data.Migrations
{
    /// <summary>
    /// Adds what Collaborative Sync needs to carry deletions: <c>deletions</c> (what was deleted here
    /// or by a sync package, without names or text), which items sync brought here, and the earlier
    /// contents of documents whose file changed.
    /// </summary>
    [DbContext(typeof(AgentXDbContext))]
    [Migration("20261229120000_AddDeletions")]
    public partial class AddDeletions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "deletions",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Kind = table.Column<string>(type: "TEXT", nullable: false),
                    KeyDigest = table.Column<string>(type: "TEXT", nullable: false),
                    DeletedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    IsLocal = table.Column<bool>(type: "INTEGER", nullable: false),
                    CollectionIds = table.Column<string>(type: "TEXT", nullable: true)
                },
                constraints: table => table.PrimaryKey("PK_deletions", x => x.Id));

            migrationBuilder.CreateIndex(
                name: "IX_deletions_Kind_KeyDigest",
                table: "deletions",
                columns: new[] { "Kind", "KeyDigest" },
                unique: true);

            foreach (var table in new[] { "documents", "annotations", "collections" })
            {
                migrationBuilder.AddColumn<bool>(
                    name: "IsFromSync",
                    table: table,
                    type: "INTEGER",
                    nullable: false,
                    defaultValue: false);
            }

            migrationBuilder.AddColumn<string>(
                name: "EarlierHashes",
                table: "documents",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "EarlierHashes", table: "documents");
            foreach (var table in new[] { "documents", "annotations", "collections" })
            {
                migrationBuilder.DropColumn(name: "IsFromSync", table: table);
            }

            migrationBuilder.DropTable(name: "deletions");
        }
    }
}
