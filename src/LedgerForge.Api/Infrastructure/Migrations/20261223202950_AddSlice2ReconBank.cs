using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerForge.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSlice2ReconBank : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "ReconFileTransferBatches",
                columns: table => new
                {
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    FileName = table.Column<string>(type: "nvarchar(200)", maxLength: 200, nullable: false),
                    ExpectedSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    ComputedSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    AttemptCount = table.Column<int>(type: "int", nullable: false),
                    TotalLines = table.Column<int>(type: "int", nullable: false),
                    MatchedCount = table.Column<int>(type: "int", nullable: false),
                    BreakCount = table.Column<int>(type: "int", nullable: false),
                    AckReceiptPath = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    DeadLetterPath = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    ReasonFilePath = table.Column<string>(type: "nvarchar(400)", maxLength: 400, nullable: true),
                    FailureCode = table.Column<string>(type: "nvarchar(32)", maxLength: 32, nullable: true),
                    FailureReason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ProcessedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReconFileTransferBatches", x => x.BatchId);
                });

            migrationBuilder.CreateTable(
                name: "ReconciliationBreaks",
                columns: table => new
                {
                    BreakId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    BatchId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    StatementLineNumber = table.Column<int>(type: "int", nullable: false),
                    ExternalReference = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    BreakType = table.Column<int>(type: "int", nullable: false),
                    Status = table.Column<int>(type: "int", nullable: false),
                    ExpectedAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    ObservedLedgerAmount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: true),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    Detail = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    ResolutionNote = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    CreatedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ResolvedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_ReconciliationBreaks", x => x.BreakId);
                    table.ForeignKey(
                        name: "FK_ReconciliationBreaks_ReconFileTransferBatches_BatchId",
                        column: x => x.BatchId,
                        principalTable: "ReconFileTransferBatches",
                        principalColumn: "BatchId",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_ReconciliationBreaks_BatchId",
                table: "ReconciliationBreaks",
                column: "BatchId");

            migrationBuilder.CreateIndex(
                name: "IX_ReconciliationBreaks_ExternalReference",
                table: "ReconciliationBreaks",
                column: "ExternalReference");

            migrationBuilder.CreateIndex(
                name: "IX_ReconciliationBreaks_Status",
                table: "ReconciliationBreaks",
                column: "Status");

            migrationBuilder.CreateIndex(
                name: "IX_ReconFileTransferBatches_FileName",
                table: "ReconFileTransferBatches",
                column: "FileName");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "ReconciliationBreaks");

            migrationBuilder.DropTable(
                name: "ReconFileTransferBatches");
        }
    }
}
