using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Remotely.Server.Migrations.PostgreSql
{
    /// <summary>Alertes d'état : postes à surveiller, absence déjà signalée, adresse de l'organisation.</summary>
    public partial class Add_OfflineAlerts : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AlertEmail",
                table: "Organizations",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "AlertWhenOffline",
                table: "Devices",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "OfflineAlertedAt",
                table: "Devices",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AlertEmail",
                table: "Organizations");

            migrationBuilder.DropColumn(
                name: "AlertWhenOffline",
                table: "Devices");

            migrationBuilder.DropColumn(
                name: "OfflineAlertedAt",
                table: "Devices");
        }
    }
}