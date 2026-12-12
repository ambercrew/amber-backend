using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Amber.Infrastructure.Migrations
{
    /// <summary>
    /// Adds blobs (files kept in object storage) with their per-user accounting, and keeps each
    /// user's last sync write beside their other counters, so finding inactive users no longer scans
    /// every cell, dropping the index that scan needed.
    /// </summary>
    public partial class AddUserBlobsAndLastWrittenAt : Migration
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

            migrationBuilder.CreateTable(
                name: "user_blob_states",
                columns: table => new
                {
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    UsedStorageInBytes = table.Column<long>(type: "bigint", nullable: false),
                    Downloads_Bytes = table.Column<long>(type: "bigint", nullable: false),
                    Downloads_StartedAt = table.Column<DateTime>(
                        type: "timestamptz",
                        nullable: true
                    ),
                    Uploads_Bytes = table.Column<long>(type: "bigint", nullable: false),
                    Uploads_StartedAt = table.Column<DateTime>(type: "timestamptz", nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_blob_states", x => x.UserId);
                    table.ForeignKey(
                        name: "FK_user_blob_states_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateTable(
                name: "user_blobs",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    UserId = table.Column<Guid>(type: "uuid", nullable: false),
                    Sha256 = table.Column<string>(
                        type: "character varying(64)",
                        maxLength: 64,
                        nullable: false
                    ),
                    SizeInBytes = table.Column<long>(type: "bigint", nullable: false),
                    UploadId = table.Column<string>(
                        type: "character varying(1024)",
                        maxLength: 1024,
                        nullable: true
                    ),
                    UploadUrlsIssuedAt = table.Column<DateTime>(
                        type: "timestamptz",
                        nullable: false
                    ),
                    CompletedAt = table.Column<DateTime>(type: "timestamptz", nullable: true),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_user_blobs", x => x.Id);
                    table.ForeignKey(
                        name: "FK_user_blobs_users_UserId",
                        column: x => x.UserId,
                        principalTable: "users",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_user_blobs_UploadUrlsIssuedAt",
                table: "user_blobs",
                column: "UploadUrlsIssuedAt",
                filter: "\"CompletedAt\" IS NULL"
            );

            migrationBuilder.CreateIndex(
                name: "IX_user_blobs_UserId_Sha256",
                table: "user_blobs",
                columns: new[] { "UserId", "Sha256" },
                unique: true
            );
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "user_blob_states");

            migrationBuilder.DropTable(name: "user_blobs");

            migrationBuilder.DropColumn(name: "LastWrittenAt", table: "user_sync_states");

            migrationBuilder.CreateIndex(
                name: "IX_sync_cells_UserId_WrittenAt",
                table: "sync_cells",
                columns: new[] { "UserId", "WrittenAt" }
            );
        }
    }
}
