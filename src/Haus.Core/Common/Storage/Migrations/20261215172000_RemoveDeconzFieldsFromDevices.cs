using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Haus.Core.Common.Storage.Migrations
{
    /// <inheritdoc />
    public partial class RemoveDeconzFieldsFromDevices : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(name: "DeviceEndpoints");

            migrationBuilder.DropColumn(name: "IsSleepy", table: "Devices");

            migrationBuilder.DropColumn(name: "NetworkAddress", table: "Devices");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsSleepy",
                table: "Devices",
                type: "INTEGER",
                nullable: false,
                defaultValue: false
            );

            migrationBuilder.AddColumn<ushort>(
                name: "NetworkAddress",
                table: "Devices",
                type: "INTEGER",
                nullable: true
            );

            migrationBuilder.CreateTable(
                name: "DeviceEndpoints",
                columns: table => new
                {
                    Id = table.Column<long>(type: "INTEGER", nullable: false).Annotation("Sqlite:Autoincrement", true),
                    DeviceId = table.Column<long>(type: "INTEGER", nullable: false),
                    EndpointId = table.Column<byte>(type: "INTEGER", nullable: false),
                    InClusters = table.Column<string>(type: "TEXT", nullable: false),
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_DeviceEndpoints", x => x.Id);
                    table.ForeignKey(
                        name: "FK_DeviceEndpoints_Devices_DeviceId",
                        column: x => x.DeviceId,
                        principalTable: "Devices",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade
                    );
                }
            );

            migrationBuilder.CreateIndex(
                name: "IX_DeviceEndpoints_DeviceId",
                table: "DeviceEndpoints",
                column: "DeviceId"
            );
        }
    }
}
