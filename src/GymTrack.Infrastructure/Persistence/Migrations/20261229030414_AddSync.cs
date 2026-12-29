using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace GymTrack.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddSync : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "SyncDocStates",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: false),
                    Version = table.Column<long>(type: "INTEGER", nullable: false),
                    Clock = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                    Hash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    PendingClock = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                    PendingHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyncDocStates", x => x.Id);
                    table.CheckConstraint("CK_SyncDocStates_Version", "\"Version\" >= 0");
                    table.ForeignKey(
                        name: "FK_SyncDocStates_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SyncLinks",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    AccountId = table.Column<string>(type: "TEXT", maxLength: 32, nullable: false),
                    Status = table.Column<int>(type: "INTEGER", nullable: false),
                    Mode = table.Column<int>(type: "INTEGER", nullable: false),
                    Epoch = table.Column<Guid>(type: "TEXT", nullable: false),
                    DeviceId = table.Column<Guid>(type: "TEXT", nullable: false),
                    Node = table.Column<string>(type: "TEXT", maxLength: 16, nullable: false),
                    LastClock = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                    Cursor = table.Column<long>(type: "INTEGER", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LastSyncAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastAttemptAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    FailureCount = table.Column<int>(type: "INTEGER", nullable: false),
                    RetryAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    LastProblem = table.Column<int>(type: "INTEGER", nullable: false),
                    BytesUsed = table.Column<long>(type: "INTEGER", nullable: true),
                    QuotaFullAt = table.Column<DateTime>(type: "TEXT", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyncLinks", x => x.Id);
                    table.CheckConstraint("CK_SyncLinks_Cursor", "\"Cursor\" >= 0");
                    table.CheckConstraint("CK_SyncLinks_Mode", "\"Mode\" BETWEEN 0 AND 2");
                    table.CheckConstraint("CK_SyncLinks_Status", "\"Status\" BETWEEN 1 AND 2");
                    table.ForeignKey(
                        name: "FK_SyncLinks_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "SyncPendingDocuments",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "TEXT", nullable: false),
                    ProfileId = table.Column<Guid>(type: "TEXT", nullable: false),
                    DocId = table.Column<string>(type: "TEXT", maxLength: 22, nullable: false),
                    Version = table.Column<long>(type: "INTEGER", nullable: false),
                    Payload = table.Column<byte[]>(type: "BLOB", nullable: false),
                    Name = table.Column<string>(type: "TEXT", maxLength: 1024, nullable: true),
                    Clock = table.Column<string>(type: "TEXT", maxLength: 40, nullable: true),
                    RemoteHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    LocalHash = table.Column<string>(type: "TEXT", maxLength: 64, nullable: true),
                    Issue = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    Rejected = table.Column<bool>(type: "INTEGER", nullable: false),
                    AppVersion = table.Column<string>(type: "TEXT", maxLength: 40, nullable: false),
                    ReceivedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_SyncPendingDocuments", x => x.Id);
                    table.CheckConstraint("CK_SyncPendingDocuments_Version", "\"Version\" > 0");
                    table.ForeignKey(
                        name: "FK_SyncPendingDocuments_Profiles_ProfileId",
                        column: x => x.ProfileId,
                        principalTable: "Profiles",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_SyncDocStates_ProfileId_Name",
                table: "SyncDocStates",
                columns: new[] { "ProfileId", "Name" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SyncLinks_ProfileId",
                table: "SyncLinks",
                column: "ProfileId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_SyncPendingDocuments_ProfileId_DocId",
                table: "SyncPendingDocuments",
                columns: new[] { "ProfileId", "DocId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "SyncDocStates");

            migrationBuilder.DropTable(
                name: "SyncLinks");

            migrationBuilder.DropTable(
                name: "SyncPendingDocuments");
        }
    }
}
