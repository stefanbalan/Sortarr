using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using Sortarr.Web.Data;

#nullable disable

namespace Sortarr.Web.Migrations
{
    [DbContext(typeof(SortarrContext))]
    [Migration("20261230000000_AddFileHistoryAndLibraryScan")]
    public partial class AddFileHistoryAndLibraryScan : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "History",
                table: "MediaFiles",
                type: "TEXT",
                nullable: false,
                defaultValue: "[]");

            migrationBuilder.AddColumn<bool>(
                name: "IsLibraryScan",
                table: "MediaJobs",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "History", table: "MediaFiles");
            migrationBuilder.DropColumn(name: "IsLibraryScan", table: "MediaJobs");
        }
    }
}
