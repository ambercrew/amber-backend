using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Amber.Infrastructure.Migrations
{
    /// <summary>
    /// Adds the per-user counters that pushes lock and update instead of running SUM/MAX over
    /// the user's cells, and makes (UserId, ServerSeq) unique.
    /// </summary>
    public partial class AddUserSyncStates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(name: "IX_sync_cells_UserId_ServerSeq", table: "sync_cells");

            // Pushes that ran concurrently could have handed out the same ServerSeq twice. Every
            // copy but the first gets a fresh number above the user's highest, so the unique index
            // below can be created and devices re-pull those cells (harmless: LWW is idempotent).
            migrationBuilder.Sql(
                """
                WITH duplicates AS (
                    SELECT "UserId", tbl, row_id, col,
                           row_number() OVER (PARTITION BY "UserId" ORDER BY "ServerSeq", tbl, row_id, col) AS n
                    FROM (
                        SELECT "UserId", tbl, row_id, col, "ServerSeq",
                               row_number() OVER (PARTITION BY "UserId", "ServerSeq" ORDER BY tbl, row_id, col) AS copy
                        FROM sync_cells
                    ) AS numbered
                    WHERE copy > 1
                ),
                highest AS (
                    SELECT "UserId", MAX("ServerSeq") AS seq FROM sync_cells GROUP BY "UserId"
                )
                UPDATE sync_cells AS c
                SET "ServerSeq" = highest.seq + duplicates.n
                FROM duplicates
                JOIN highest ON highest."UserId" = duplicates."UserId"
                WHERE c."UserId" = duplicates."UserId"
                  AND c.tbl = duplicates.tbl
                  AND c.row_id = duplicates.row_id
                  AND c.col = duplicates.col;
                """
            );

            migrationBuilder.CreateTable(
                name: "user_sync_states",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    LastServerSeq = table.Column<long>(type: "bigint", nullable: false),
                    UsedStorageInBytes = table.Column<long>(type: "bigint", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_sync_states", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_user_sync_states_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_sync_cells_UserId_ServerSeq",
                table: "sync_cells",
                columns: new[] { "UserId", "ServerSeq" },
                unique: true
            );

            // Users without cells get a zeroed row too; pushes also create a missing one.
            migrationBuilder.Sql(
                """
                INSERT INTO user_sync_states ("UserId", "LastServerSeq", "UsedStorageInBytes")
                SELECT u."Id", COALESCE(MAX(c."ServerSeq"), 0), COALESCE(SUM(c."SizeInBytes"), 0)
                FROM users AS u
                LEFT JOIN sync_cells AS c ON c."UserId" = u."Id"
                GROUP BY u."Id";
                """
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "user_sync_states");

            migrationBuilder.DropIndex(name: "IX_sync_cells_UserId_ServerSeq", table: "sync_cells");

            migrationBuilder.CreateIndex(
                name: "IX_sync_cells_UserId_ServerSeq",
                table: "sync_cells",
                columns: new[] { "UserId", "ServerSeq" }
            );
        }
    }
}
