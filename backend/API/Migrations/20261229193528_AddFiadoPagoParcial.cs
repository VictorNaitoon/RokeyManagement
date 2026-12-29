using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace API.Migrations
{
    /// <inheritdoc />
    public partial class AddFiadoPagoParcial : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "IdCaja",
                table: "venta",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "FechaPago",
                table: "pago",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "IdCaja",
                table: "pago",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "IdUsuario",
                table: "pago",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_venta_IdCaja",
                table: "venta",
                column: "IdCaja");

            migrationBuilder.CreateIndex(
                name: "IX_pago_IdCaja",
                table: "pago",
                column: "IdCaja");

            migrationBuilder.CreateIndex(
                name: "IX_pago_IdUsuario",
                table: "pago",
                column: "IdUsuario");

            migrationBuilder.AddForeignKey(
                name: "FK_pago_caja_IdCaja",
                table: "pago",
                column: "IdCaja",
                principalTable: "caja",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_pago_usuario_IdUsuario",
                table: "pago",
                column: "IdUsuario",
                principalTable: "usuario",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);

            migrationBuilder.AddForeignKey(
                name: "FK_venta_caja_IdCaja",
                table: "venta",
                column: "IdCaja",
                principalTable: "caja",
                principalColumn: "Id",
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_pago_caja_IdCaja",
                table: "pago");

            migrationBuilder.DropForeignKey(
                name: "FK_pago_usuario_IdUsuario",
                table: "pago");

            migrationBuilder.DropForeignKey(
                name: "FK_venta_caja_IdCaja",
                table: "venta");

            migrationBuilder.DropIndex(
                name: "IX_venta_IdCaja",
                table: "venta");

            migrationBuilder.DropIndex(
                name: "IX_pago_IdCaja",
                table: "pago");

            migrationBuilder.DropIndex(
                name: "IX_pago_IdUsuario",
                table: "pago");

            migrationBuilder.DropColumn(
                name: "IdCaja",
                table: "venta");

            migrationBuilder.DropColumn(
                name: "FechaPago",
                table: "pago");

            migrationBuilder.DropColumn(
                name: "IdCaja",
                table: "pago");

            migrationBuilder.DropColumn(
                name: "IdUsuario",
                table: "pago");
        }
    }
}
