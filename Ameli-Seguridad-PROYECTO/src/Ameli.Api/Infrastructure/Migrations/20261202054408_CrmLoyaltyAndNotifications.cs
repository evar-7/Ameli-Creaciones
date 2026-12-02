using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ameli.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class CrmLoyaltyAndNotifications : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "promo_email_enabled",
                table: "users",
                type: "bit",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<int>(
                name: "earned_points",
                table: "customer_orders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "points_awarded_at_utc",
                table: "customer_orders",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "points_expire_at_utc",
                table: "customer_orders",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<decimal>(
                name: "redeemed_amount",
                table: "customer_orders",
                type: "decimal(18,2)",
                nullable: false,
                defaultValue: 0m);

            migrationBuilder.AddColumn<int>(
                name: "redeemed_points",
                table: "customer_orders",
                type: "int",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "loyalty_point_lots",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    owner_user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    source_order_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    granted_points = table.Column<int>(type: "int", nullable: false),
                    remaining_points = table.Column<int>(type: "int", nullable: false),
                    granted_at_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    expires_at_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_loyalty_point_lots", x => x.id);
                    table.ForeignKey(
                        name: "FK_loyalty_point_lots_customer_orders_source_order_id",
                        column: x => x.source_order_id,
                        principalTable: "customer_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_loyalty_point_lots_users_owner_user_id",
                        column: x => x.owner_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "loyalty_redemptions",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    owner_user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    order_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    points = table.Column<int>(type: "int", nullable: false),
                    amount = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    refunded_at_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_loyalty_redemptions", x => x.id);
                    table.ForeignKey(
                        name: "FK_loyalty_redemptions_customer_orders_order_id",
                        column: x => x.order_id,
                        principalTable: "customer_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_loyalty_redemptions_users_owner_user_id",
                        column: x => x.owner_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "loyalty_redemption_allocations",
                columns: table => new
                {
                    redemption_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    lot_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    points = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_loyalty_redemption_allocations", x => new { x.redemption_id, x.lot_id });
                    table.ForeignKey(
                        name: "FK_loyalty_redemption_allocations_loyalty_point_lots_lot_id",
                        column: x => x.lot_id,
                        principalTable: "loyalty_point_lots",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_loyalty_redemption_allocations_loyalty_redemptions_redemption_id",
                        column: x => x.redemption_id,
                        principalTable: "loyalty_redemptions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_loyalty_point_lots_owner_user_id_expires_at_utc",
                table: "loyalty_point_lots",
                columns: new[] { "owner_user_id", "expires_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_loyalty_point_lots_source_order_id",
                table: "loyalty_point_lots",
                column: "source_order_id");

            migrationBuilder.CreateIndex(
                name: "IX_loyalty_redemption_allocations_lot_id",
                table: "loyalty_redemption_allocations",
                column: "lot_id");

            migrationBuilder.CreateIndex(
                name: "IX_loyalty_redemptions_order_id",
                table: "loyalty_redemptions",
                column: "order_id",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_loyalty_redemptions_owner_user_id",
                table: "loyalty_redemptions",
                column: "owner_user_id");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "loyalty_redemption_allocations");

            migrationBuilder.DropTable(
                name: "loyalty_point_lots");

            migrationBuilder.DropTable(
                name: "loyalty_redemptions");

            migrationBuilder.DropColumn(
                name: "promo_email_enabled",
                table: "users");

            migrationBuilder.DropColumn(
                name: "earned_points",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "points_awarded_at_utc",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "points_expire_at_utc",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "redeemed_amount",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "redeemed_points",
                table: "customer_orders");
        }
    }
}
