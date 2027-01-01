using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Amber.Infrastructure.Migrations
{
    /// <summary>
    /// Keeps each user's last sync write beside their other counters, so finding inactive users no
    /// longer scans every cell, and drops the index that scan needed.
    /// </summary>
    public partial class AddUserSyncStateLastWrittenAt : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "LastWrittenAt",
                table: "user_sync_states",
                type: "timestamptz",
                nullable: true
            );

            // Without this, users who synced before would count as inactive from their registration
            // date, and the cleanup job would delete them.
            migrationBuilder.Sql(
                """
                UPDATE user_sync_states AS s
                SET "LastWrittenAt" = c.last
                FROM (
                    SELECT "UserId", MAX("WrittenAt") AS last FROM sync_cells GROUP BY "UserId"
                ) AS c
                WHERE c."UserId" = s."UserId";
                """
            );

            // Only finding inactive users read it. Dropped after the backfill, which uses it too.
            migrationBuilder.DropIndex(name: "IX_sync_cells_UserId_WrittenAt", table: "sync_cells");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "LastWrittenAt", table: "user_sync_states");

            migrationBuilder.CreateIndex(
                name: "IX_sync_cells_UserId_WrittenAt",
                table: "sync_cells",
                columns: new[] { "UserId", "WrittenAt" }
            );
        }
    }
}
