using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Data.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class AddDevicePairingFields : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "created_at",
                table: "pairing_tokens",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "created_by",
                table: "pairing_tokens",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "default_group_id",
                table: "pairing_tokens",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "label",
                table: "pairing_tokens",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "max_uses",
                table: "pairing_tokens",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "revoked_at",
                table: "pairing_tokens",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.AddColumn<int>(
                name: "used_count",
                table: "pairing_tokens",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "created_at",
                table: "devices",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: new DateTimeOffset(new DateTime(1, 1, 1, 0, 0, 0, 0, DateTimeKind.Unspecified), new TimeSpan(0, 0, 0, 0, 0)));

            migrationBuilder.AddColumn<string>(
                name: "hostname",
                table: "devices",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "machine_fingerprint",
                table: "devices",
                type: "character varying(128)",
                maxLength: 128,
                nullable: true);

            migrationBuilder.AddColumn<DateTimeOffset>(
                name: "revoked_at",
                table: "devices",
                type: "timestamp with time zone",
                nullable: true);

            migrationBuilder.CreateIndex(
                name: "IX_pairing_tokens_default_group_id",
                table: "pairing_tokens",
                column: "default_group_id");

            migrationBuilder.CreateIndex(
                name: "ix_devices_machine_fingerprint",
                table: "devices",
                column: "machine_fingerprint");

            migrationBuilder.AddForeignKey(
                name: "FK_pairing_tokens_device_groups_default_group_id",
                table: "pairing_tokens",
                column: "default_group_id",
                principalTable: "device_groups",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_pairing_tokens_device_groups_default_group_id",
                table: "pairing_tokens");

            migrationBuilder.DropIndex(
                name: "IX_pairing_tokens_default_group_id",
                table: "pairing_tokens");

            migrationBuilder.DropIndex(
                name: "ix_devices_machine_fingerprint",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "created_at",
                table: "pairing_tokens");

            migrationBuilder.DropColumn(
                name: "created_by",
                table: "pairing_tokens");

            migrationBuilder.DropColumn(
                name: "default_group_id",
                table: "pairing_tokens");

            migrationBuilder.DropColumn(
                name: "label",
                table: "pairing_tokens");

            migrationBuilder.DropColumn(
                name: "max_uses",
                table: "pairing_tokens");

            migrationBuilder.DropColumn(
                name: "revoked_at",
                table: "pairing_tokens");

            migrationBuilder.DropColumn(
                name: "used_count",
                table: "pairing_tokens");

            migrationBuilder.DropColumn(
                name: "created_at",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "hostname",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "machine_fingerprint",
                table: "devices");

            migrationBuilder.DropColumn(
                name: "revoked_at",
                table: "devices");
        }
    }
}
