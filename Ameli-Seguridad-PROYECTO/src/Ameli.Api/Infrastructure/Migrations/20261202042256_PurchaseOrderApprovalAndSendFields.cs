using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Ameli.Api.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class PurchaseOrderApprovalAndSendFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "approved_at_utc",
                table: "purchase_orders",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "approved_by_name",
                table: "purchase_orders",
                type: "nvarchar(160)",
                maxLength: 160,
                nullable: false,
                defaultValue: "");

            migrationBuilder.AddColumn<Guid>(
                name: "approved_by_user_id",
                table: "purchase_orders",
                type: "uniqueidentifier",
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "sent_at_utc",
                table: "purchase_orders",
                type: "datetimeoffset",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_purchase_orders_approved_by_user_id",
                table: "purchase_orders",
                column: "approved_by_user_id");

            migrationBuilder.AddForeignKey(
                name: "FK_purchase_orders_users_approved_by_user_id",
                table: "purchase_orders",
                column: "approved_by_user_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_purchase_orders_users_approved_by_user_id",
                table: "purchase_orders");

            migrationBuilder.DropIndex(
                name: "IX_purchase_orders_approved_by_user_id",
                table: "purchase_orders");

            migrationBuilder.DropColumn(
                name: "approved_at_utc",
                table: "purchase_orders");

            migrationBuilder.DropColumn(
                name: "approved_by_name",
                table: "purchase_orders");

            migrationBuilder.DropColumn(
                name: "approved_by_user_id",
                table: "purchase_orders");

            migrationBuilder.DropColumn(
                name: "sent_at_utc",
                table: "purchase_orders");
        }
    }
}
