using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ameli.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PurchaseOrderReceptionTracking : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "purchase_order_receptions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    purchase_order_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    supplier_document = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    reception_date = table.Column<DateOnly>(type: "date", nullable: false),
                    registered_at_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    registered_by_user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    registered_by_name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_purchase_order_receptions", x => x.id);
                    table.ForeignKey(
                        name: "FK_purchase_order_receptions_purchase_orders_purchase_order_id",
                        column: x => x.purchase_order_id,
                        principalTable: "purchase_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_order_receptions_users_registered_by_user_id",
                        column: x => x.registered_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_purchase_order_receptions_purchase_order_id_registered_at_utc",
                table: "purchase_order_receptions",
                columns: new[] { "purchase_order_id", "registered_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_purchase_order_receptions_registered_by_user_id",
                table: "purchase_order_receptions",
                column: "registered_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_order_receptions_supplier_document",
                table: "purchase_order_receptions",
                column: "supplier_document",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "purchase_order_receptions");
        }
    }
}
