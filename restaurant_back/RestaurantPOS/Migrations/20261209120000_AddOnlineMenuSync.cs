using Microsoft.EntityFrameworkCore.Infrastructure;
using Microsoft.EntityFrameworkCore.Migrations;
using RestaurantPOS.Db;

#nullable disable

namespace RestaurantPOS.Migrations
{
    /// <summary>
    /// Online menu sync: link/client tables, SyncId on Items/Tags, online order fields on CustomerOrders.
    /// Every statement is idempotent, so it is safe on existing customer databases.
    /// </summary>
    [DbContext(typeof(DbConfig))]
    [Migration("20261209120000_AddOnlineMenuSync")]
    public partial class AddOnlineMenuSync : Migration
    {
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(OnlineSyncSchemaSql.EnsureSchemaSql());
        }

        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql(
                """
                DROP TABLE IF EXISTS `OnlineSyncLinks`;
                DROP TABLE IF EXISTS `OnlineSyncClients`;
                """);
        }
    }
}
