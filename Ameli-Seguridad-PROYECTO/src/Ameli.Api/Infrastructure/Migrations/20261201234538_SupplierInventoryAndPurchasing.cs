using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ameli.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SupplierInventoryAndPurchasing : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(name: "before_json", table: "security_events", type: "nvarchar(max)", maxLength: 12000,
                nullable: false, oldClrType: typeof(string), oldType: "nvarchar(4000)", oldMaxLength: 4000);
            migrationBuilder.AlterColumn<string>(name: "after_json", table: "security_events", type: "nvarchar(max)", maxLength: 12000,
                nullable: false, oldClrType: typeof(string), oldType: "nvarchar(4000)", oldMaxLength: 4000);
            migrationBuilder.AddColumn<string>(
                name: "address",
                table: "suppliers",
                type: "nvarchar(500)",
                maxLength: 500,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "revision",
                table: "suppliers",
                type: "uniqueidentifier",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "last_inventory_movement_at_utc",
                table: "base_products",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.Sql("EXEC(N'UPDATE [suppliers] SET [revision] = NEWID() WHERE [revision] = ''00000000-0000-0000-0000-000000000000'';');");

            migrationBuilder.CreateTable(
                name: "demand_projections",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    product_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    product_revision = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    owner_user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    session_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    generated_at_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    horizon_days = table.Column<int>(type: "int", nullable: false),
                    available_stock = table.Column<int>(type: "int", nullable: false),
                    result_json = table.Column<string>(type: "nvarchar(max)", maxLength: 6000, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_demand_projections", x => x.id);
                    table.ForeignKey(
                        name: "FK_demand_projections_base_products_product_id",
                        column: x => x.product_id,
                        principalTable: "base_products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "inventory_movements",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    product_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    request_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    fingerprint = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    sku = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    product_name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    type = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    quantity = table.Column<int>(type: "int", nullable: false),
                    balance_before = table.Column<int>(type: "int", nullable: false),
                    balance_after = table.Column<int>(type: "int", nullable: false),
                    reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    observation = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    occurred_at_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    responsible_user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    responsible_name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    responsible_role = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_inventory_movements", x => x.id);
                    table.CheckConstraint("CK_inventory_movements_balances", "[balance_before] >= 0 AND [balance_after] >= 0 AND [quantity] >= 0");
                    table.ForeignKey(
                        name: "FK_inventory_movements_base_products_product_id",
                        column: x => x.product_id,
                        principalTable: "base_products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "purchase_orders",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    revision = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    request_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    fingerprint = table.Column<string>(type: "varchar(64)", unicode: false, maxLength: 64, nullable: false),
                    number = table.Column<string>(type: "varchar(40)", unicode: false, maxLength: 40, nullable: false),
                    supplier_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    supplier_snapshot_json = table.Column<string>(type: "nvarchar(max)", maxLength: 8000, nullable: false),
                    status = table.Column<string>(type: "nvarchar(30)", maxLength: 30, nullable: false),
                    expected_date = table.Column<DateOnly>(type: "date", nullable: false),
                    total = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    created_by_user_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    created_by_name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    created_at_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    updated_at_utc = table.Column<DateTimeOffset>(type: "datetimeoffset", nullable: false),
                    cancellation_reason = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: false),
                    source_forecast_id = table.Column<Guid>(type: "uniqueidentifier", nullable: true),
                    human_reviewed = table.Column<bool>(type: "bit", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_purchase_orders", x => x.id);
                    table.ForeignKey(
                        name: "FK_purchase_orders_suppliers_supplier_id",
                        column: x => x.supplier_id,
                        principalTable: "suppliers",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_orders_users_created_by_user_id",
                        column: x => x.created_by_user_id,
                        principalTable: "users",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "purchase_order_lines",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    purchase_order_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    product_id = table.Column<Guid>(type: "uniqueidentifier", nullable: false),
                    sku = table.Column<string>(type: "nvarchar(40)", maxLength: 40, nullable: false),
                    product_name = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    quantity = table.Column<int>(type: "int", nullable: false),
                    unit_cost = table.Column<decimal>(type: "decimal(18,2)", precision: 18, scale: 2, nullable: false),
                    received_quantity = table.Column<int>(type: "int", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_purchase_order_lines", x => x.id);
                    table.CheckConstraint("CK_purchase_lines_quantities", "[quantity] > 0 AND [unit_cost] >= 0 AND [received_quantity] >= 0 AND [received_quantity] <= [quantity]");
                    table.ForeignKey(
                        name: "FK_purchase_order_lines_base_products_product_id",
                        column: x => x.product_id,
                        principalTable: "base_products",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_purchase_order_lines_purchase_orders_purchase_order_id",
                        column: x => x.purchase_order_id,
                        principalTable: "purchase_orders",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.AddCheckConstraint(
                name: "CK_base_products_stock_nonnegative",
                table: "base_products",
                sql: "[stock_quantity] >= 0");

            migrationBuilder.CreateIndex(
                name: "IX_demand_projections_product_id_generated_at_utc",
                table: "demand_projections",
                columns: new[] { "product_id", "generated_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_inventory_movements_product_id_occurred_at_utc",
                table: "inventory_movements",
                columns: new[] { "product_id", "occurred_at_utc" });

            migrationBuilder.CreateIndex(
                name: "IX_inventory_movements_responsible_user_id_request_id",
                table: "inventory_movements",
                columns: new[] { "responsible_user_id", "request_id" },
                unique: true,
                filter: "[request_id] IS NOT NULL");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_order_lines_product_id",
                table: "purchase_order_lines",
                column: "product_id");

            migrationBuilder.CreateIndex(
                name: "IX_purchase_order_lines_purchase_order_id_product_id",
                table: "purchase_order_lines",
                columns: new[] { "purchase_order_id", "product_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_purchase_orders_created_by_user_id_request_id",
                table: "purchase_orders",
                columns: new[] { "created_by_user_id", "request_id" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_purchase_orders_number",
                table: "purchase_orders",
                column: "number",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_purchase_orders_supplier_id_status",
                table: "purchase_orders",
                columns: new[] { "supplier_id", "status" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AlterColumn<string>(name: "before_json", table: "security_events", type: "nvarchar(4000)", maxLength: 4000,
                nullable: false, oldClrType: typeof(string), oldType: "nvarchar(max)", oldMaxLength: 12000);
            migrationBuilder.AlterColumn<string>(name: "after_json", table: "security_events", type: "nvarchar(4000)", maxLength: 4000,
                nullable: false, oldClrType: typeof(string), oldType: "nvarchar(max)", oldMaxLength: 12000);
            migrationBuilder.DropTable(
                name: "demand_projections");

            migrationBuilder.DropTable(
                name: "inventory_movements");

            migrationBuilder.DropTable(
                name: "purchase_order_lines");

            migrationBuilder.DropTable(
                name: "purchase_orders");

            migrationBuilder.DropCheckConstraint(
                name: "CK_base_products_stock_nonnegative",
                table: "base_products");

            migrationBuilder.DropColumn(
                name: "address",
                table: "suppliers");

            migrationBuilder.DropColumn(
                name: "revision",
                table: "suppliers");

            migrationBuilder.DropColumn(
                name: "last_inventory_movement_at_utc",
                table: "base_products");
        }
    }
}
