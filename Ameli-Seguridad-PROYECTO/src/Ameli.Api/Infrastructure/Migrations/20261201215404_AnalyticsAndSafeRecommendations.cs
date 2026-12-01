using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ameli.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AnalyticsAndSafeRecommendations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "dimensions_captured_at_sale", table: "customer_order_items", type: "bit", nullable: false, defaultValue: false);
            migrationBuilder.AddColumn<string>(
                name: "channel",
                table: "customer_orders",
                type: "nvarchar(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "No registrado");

            migrationBuilder.AddColumn<Guid>(
                name: "category_id",
                table: "customer_order_items",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "category_name",
                table: "customer_order_items",
                type: "nvarchar(120)",
                maxLength: 120,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "colors_json",
                table: "customer_order_items",
                type: "nvarchar(2000)",
                maxLength: 2000,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "material",
                table: "customer_order_items",
                type: "nvarchar(80)",
                maxLength: 80,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "species",
                table: "customer_order_items",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<string>(
                name: "style",
                table: "customer_order_items",
                type: "nvarchar(40)",
                maxLength: 40,
                nullable: false,
                defaultValue: "");

            // Historical dimensions were never recorded. Backfill once and keep the origin flag false.
            // The UI and exports disclose this limitation instead of presenting it as a sale-time snapshot.
            migrationBuilder.Sql("""
                EXEC(N'UPDATE i SET category_id = p.category_id, category_name = c.name,
                    species = COALESCE(NULLIF(pet.species, N''''), p.species), material = p.material,
                    colors_json = CASE WHEN ISJSON(p.colors_json) = 1 THEN p.colors_json ELSE N''[]'' END,
                    style = p.style
                FROM customer_order_items i
                INNER JOIN base_products p ON p.id = i.product_id
                INNER JOIN product_categories c ON c.id = p.category_id
                LEFT JOIN pet_profiles pet ON pet.id = i.pet_id
                WHERE i.dimensions_captured_at_sale = 0;');
                """);

            migrationBuilder.CreateTable(
                name: "inventory_purchase_drafts",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    snapshot_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    product_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    product_name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    quantity = table.Column<int>(type: "int", nullable: false),
                    human_reviewed = table.Column<bool>(type: "bit", nullable: false),
                    validated_accuracy_percent = table.Column<decimal>(type: "decimal(6,2)", precision: 6, scale: 2, nullable: true),
                    created_at_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    status = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_purchase_drafts", x => x.id);
                    table.ForeignKey(
                        name: "FK_inventory_purchase_drafts_base_products_product_id",
                        column: x => x.product_id,
                        principalTable: "base_products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_inventory_purchase_drafts_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "recommendation_observations",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    batch_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    product_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    occurred_at_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    species = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    size = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    category_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    category_name = table.Column<string>(type: "nvarchar(120)", maxLength: 120, nullable: false),
                    material = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    colors_json = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: false),
                    style = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    source = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    channel = table.Column<string>(type: "nvarchar(20)", maxLength: 20, nullable: false),
                    customer_first_purchase_at_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_recommendation_observations", x => x.id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_customer_orders_created_at_utc_channel_status",
                table: "customer_orders",
                columns: new[] { "created_at_utc", "channel", "status" });

            migrationBuilder.CreateIndex(
                name: "IX_inventory_purchase_drafts_created_by_user_id",
                table: "inventory_purchase_drafts",
                column: "created_by_user_id");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_purchase_drafts_product_id",
                table: "inventory_purchase_drafts",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "IX_inventory_purchase_drafts_snapshot_id_product_id",
                table: "inventory_purchase_drafts",
                columns: new[] { "snapshot_id", "product_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_recommendation_observations_batch_id_product_id",
                table: "recommendation_observations",
                columns: new[] { "batch_id", "product_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_recommendation_observations_occurred_at_utc_species",
                table: "recommendation_observations",
                columns: new[] { "occurred_at_utc", "species" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(name: "dimensions_captured_at_sale", table: "customer_order_items");
            migrationBuilder.DropTable(
                name: "inventory_purchase_drafts");

            migrationBuilder.DropTable(
                name: "recommendation_observations");

            migrationBuilder.DropIndex(
                name: "IX_customer_orders_created_at_utc_channel_status",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "channel",
                table: "customer_orders");

            migrationBuilder.DropColumn(
                name: "category_id",
                table: "customer_order_items");

            migrationBuilder.DropColumn(
                name: "category_name",
                table: "customer_order_items");

            migrationBuilder.DropColumn(
                name: "colors_json",
                table: "customer_order_items");

            migrationBuilder.DropColumn(
                name: "material",
                table: "customer_order_items");

            migrationBuilder.DropColumn(
                name: "species",
                table: "customer_order_items");

            migrationBuilder.DropColumn(
                name: "style",
                table: "customer_order_items");
        }
    }
}
