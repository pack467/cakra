using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Server.Data.Migrations.Postgres
{
    /// <inheritdoc />
    public partial class AddSessionBillingAndSegments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_sessions_member_id",
                table: "sessions");

            migrationBuilder.AddColumn<int>(
                name: "end_reason",
                table: "sessions",
                type: "integer",
                nullable: true);

            migrationBuilder.AddColumn<Guid>(
                name: "ended_by_operator_id",
                table: "sessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "one_minute_warning_sent",
                table: "sessions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "postpaid_status",
                table: "sessions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.AddColumn<long>(
                name: "prepaid_credit",
                table: "sessions",
                type: "bigint",
                nullable: false,
                defaultValue: 0L);

            migrationBuilder.AddColumn<bool>(
                name: "pricing_anomaly_flagged",
                table: "sessions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<Guid>(
                name: "started_by_operator_id",
                table: "sessions",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddColumn<bool>(
                name: "ten_minute_warning_sent",
                table: "sessions",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "type",
                table: "sessions",
                type: "integer",
                nullable: false,
                defaultValue: 0);

            migrationBuilder.CreateTable(
                name: "session_segments",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    session_id = table.Column<Guid>(type: "uuid", nullable: false),
                    sequence = table.Column<int>(type: "integer", nullable: false),
                    device_id = table.Column<Guid>(type: "uuid", nullable: false),
                    pc_class = table.Column<int>(type: "integer", nullable: false),
                    pricing_profile_id = table.Column<Guid>(type: "uuid", nullable: true),
                    started_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    ended_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    is_billable = table.Column<bool>(type: "boolean", nullable: false),
                    kind = table.Column<int>(type: "integer", nullable: false),
                    charged = table.Column<long>(type: "bigint", nullable: false),
                    notes = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_session_segments", x => x.id);
                    table.ForeignKey(
                        name: "FK_session_segments_devices_device_id",
                        column: x => x.device_id,
                        principalTable: "devices",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_session_segments_pricing_profiles_pricing_profile_id",
                        column: x => x.pricing_profile_id,
                        principalTable: "pricing_profiles",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                    table.ForeignKey(
                        name: "FK_session_segments_sessions_session_id",
                        column: x => x.session_id,
                        principalTable: "sessions",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "ix_sessions_active_device",
                table: "sessions",
                column: "device_id",
                unique: true,
                filter: "status IN (0, 1, 2)");

            migrationBuilder.CreateIndex(
                name: "ix_sessions_active_member",
                table: "sessions",
                column: "member_id",
                unique: true,
                filter: "member_id IS NOT NULL AND status IN (0, 1, 2)");

            migrationBuilder.CreateIndex(
                name: "IX_sessions_ended_by_operator_id",
                table: "sessions",
                column: "ended_by_operator_id");

            migrationBuilder.CreateIndex(
                name: "IX_sessions_started_by_operator_id",
                table: "sessions",
                column: "started_by_operator_id");

            migrationBuilder.CreateIndex(
                name: "IX_session_segments_device_id",
                table: "session_segments",
                column: "device_id");

            migrationBuilder.CreateIndex(
                name: "IX_session_segments_pricing_profile_id",
                table: "session_segments",
                column: "pricing_profile_id");

            migrationBuilder.CreateIndex(
                name: "ix_session_segments_session_id_sequence",
                table: "session_segments",
                columns: new[] { "session_id", "sequence" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_sessions_users_ended_by_operator_id",
                table: "sessions",
                column: "ended_by_operator_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);

            migrationBuilder.AddForeignKey(
                name: "FK_sessions_users_started_by_operator_id",
                table: "sessions",
                column: "started_by_operator_id",
                principalTable: "users",
                principalColumn: "id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_sessions_users_ended_by_operator_id",
                table: "sessions");

            migrationBuilder.DropForeignKey(
                name: "FK_sessions_users_started_by_operator_id",
                table: "sessions");

            migrationBuilder.DropTable(
                name: "session_segments");

            migrationBuilder.DropIndex(
                name: "ix_sessions_active_device",
                table: "sessions");

            migrationBuilder.DropIndex(
                name: "ix_sessions_active_member",
                table: "sessions");

            migrationBuilder.DropIndex(
                name: "IX_sessions_ended_by_operator_id",
                table: "sessions");

            migrationBuilder.DropIndex(
                name: "IX_sessions_started_by_operator_id",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "end_reason",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "ended_by_operator_id",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "one_minute_warning_sent",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "postpaid_status",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "prepaid_credit",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "pricing_anomaly_flagged",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "started_by_operator_id",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "ten_minute_warning_sent",
                table: "sessions");

            migrationBuilder.DropColumn(
                name: "type",
                table: "sessions");

            migrationBuilder.CreateIndex(
                name: "IX_sessions_member_id",
                table: "sessions",
                column: "member_id");
        }
    }
}
