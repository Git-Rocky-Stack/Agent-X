using AgentX.Core.Data;
using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace AgentX.Core.Data.Migrations
{
    /// <summary>
    /// Adds the file type to <c>search_history</c>, so that a saved search comes back narrowed to
    /// the same kind of document.
    /// </summary>
    [DbContext(typeof(AgentXDbContext))]
    [Migration("20261223120000_AddSearchFileTypeFilter")]
    public partial class AddSearchFileTypeFilter : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "FileTypeFilter",
                table: "search_history",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "FileTypeFilter",
                table: "search_history");
        }
    }
}
