using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace LedgerForge.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddSlice3RoutingLayer : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "RoutedPaymentRecords",
                columns: table => new
                {
                    RoutingId = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    MessageId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    Channel = table.Column<int>(type: "int", nullable: false),
                    PayloadHashSha256 = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    EndToEndReference = table.Column<string>(type: "nvarchar(64)", maxLength: 64, nullable: false),
                    Amount = table.Column<decimal>(type: "decimal(19,4)", precision: 19, scale: 4, nullable: false),
                    Currency = table.Column<string>(type: "nvarchar(3)", maxLength: 3, nullable: false),
                    ValueDateUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    Destination = table.Column<int>(type: "int", nullable: false),
                    RuleMatched = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    LedgerTransactionId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    ReconBreakId = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    CorrelationId = table.Column<string>(type: "nvarchar(128)", maxLength: 128, nullable: false),
                    ProcessedAtUtc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    ResponseBodyJson = table.Column<string>(type: "nvarchar(max)", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_RoutedPaymentRecords", x => x.RoutingId);
                });

            migrationBuilder.CreateIndex(
                name: "IX_RoutedPaymentRecords_Channel_MessageId",
                table: "RoutedPaymentRecords",
                columns: new[] { "Channel", "MessageId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_RoutedPaymentRecords_Destination",
                table: "RoutedPaymentRecords",
                column: "Destination");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "RoutedPaymentRecords");
        }
    }
}
