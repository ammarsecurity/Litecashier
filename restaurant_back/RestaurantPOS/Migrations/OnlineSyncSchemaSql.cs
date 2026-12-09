namespace RestaurantPOS.Migrations;

/// <summary>
/// Idempotent MySQL schema for the online menu sync. Runs from the migration and again on every startup,
/// because the cloud runs with ApplyMigrationsOnStartup=false and baselined installs may skip migrations.
/// </summary>
internal static class OnlineSyncSchemaSql
{
    public static string EnsureSchemaSql()
    {
        var parts = new List<string>
        {
            """
            CREATE TABLE IF NOT EXISTS `OnlineSyncLinks` (
                `Id` int NOT NULL AUTO_INCREMENT,
                `CommercialUserId` int NOT NULL,
                `KeyHash` varchar(64) CHARACTER SET utf8mb4 NOT NULL,
                `KeyPrefix` varchar(16) CHARACTER SET utf8mb4 NOT NULL,
                `IsEnabled` tinyint(1) NOT NULL DEFAULT 0,
                `LastSeenAt` datetime(6) NULL,
                `LastMenuPushAt` datetime(6) NULL,
                `MenuHash` varchar(64) CHARACTER SET utf8mb4 NULL,
                `ClientMachine` varchar(100) CHARACTER SET utf8mb4 NULL,
                `ClientVersion` varchar(50) CHARACTER SET utf8mb4 NULL,
                `InsertDate` datetime(6) NOT NULL,
                `UpdateDate` datetime(6) NOT NULL,
                `IsDeleted` tinyint(1) NOT NULL DEFAULT 0,
                CONSTRAINT `PK_OnlineSyncLinks` PRIMARY KEY (`Id`),
                UNIQUE KEY `IX_OnlineSyncLinks_CommercialUserId` (`CommercialUserId`),
                KEY `IX_OnlineSyncLinks_KeyHash` (`KeyHash`)
            ) CHARACTER SET utf8mb4;
            """,
            """
            CREATE TABLE IF NOT EXISTS `OnlineSyncClients` (
                `Id` int NOT NULL AUTO_INCREMENT,
                `CommercialUserId` int NOT NULL,
                `CloudBaseUrl` varchar(300) CHARACTER SET utf8mb4 NOT NULL,
                `SyncKey` varchar(200) CHARACTER SET utf8mb4 NOT NULL,
                `IsEnabled` tinyint(1) NOT NULL DEFAULT 0,
                `RemoteCommercialUserId` int NULL,
                `RemoteRestaurantName` varchar(200) CHARACTER SET utf8mb4 NULL,
                `LastConnectedAt` datetime(6) NULL,
                `LastMenuPushAt` datetime(6) NULL,
                `LastMenuHash` varchar(64) CHARACTER SET utf8mb4 NULL,
                `LastOrdersPullAt` datetime(6) NULL,
                `OrdersImportedCount` int NOT NULL DEFAULT 0,
                `LastError` varchar(2000) CHARACTER SET utf8mb4 NULL,
                `LastErrorAt` datetime(6) NULL,
                `InsertDate` datetime(6) NOT NULL,
                `UpdateDate` datetime(6) NOT NULL,
                `IsDeleted` tinyint(1) NOT NULL DEFAULT 0,
                CONSTRAINT `PK_OnlineSyncClients` PRIMARY KEY (`Id`),
                UNIQUE KEY `IX_OnlineSyncClients_CommercialUserId` (`CommercialUserId`)
            ) CHARACTER SET utf8mb4;
            """,
            MigrationBootstrapSql.EnsureNullableColumnSql("Items", "SyncId", "varchar(36) CHARACTER SET utf8mb4"),
            MigrationBootstrapSql.EnsureNullableColumnSql("Tags", "SyncId", "varchar(36) CHARACTER SET utf8mb4"),
            MigrationBootstrapSql.EnsureNullableColumnSql("CustomerOrders", "OnlineOrderId", "int"),
            MigrationBootstrapSql.EnsureNullableColumnSql("CustomerOrders", "OnlineStatusSignature", "varchar(200) CHARACTER SET utf8mb4"),
            MigrationBootstrapSql.EnsureNullableColumnSql("CustomerOrders", "OnlineSyncStatus", "varchar(20) CHARACTER SET utf8mb4"),
            MigrationBootstrapSql.EnsureNullableColumnSql("CustomerOrders", "OnlineReceivedAt", "datetime(6)"),
            EnsureIndexSql("Items", "IX_Items_SyncId", "`SyncId`"),
            EnsureIndexSql("Tags", "IX_Tags_SyncId", "`SyncId`"),
            EnsureIndexSql("CustomerOrders", "IX_CustomerOrders_OnlineOrderId", "`OnlineOrderId`"),
            EnsureIndexSql("CustomerOrders", "IX_CustomerOrders_OnlineSyncStatus", "`OnlineSyncStatus`"),
        };

        return string.Join(Environment.NewLine, parts);
    }

    private static string EnsureIndexSql(string table, string indexName, string columns)
    {
        return $"""
            SET @idx_exists := (
              SELECT COUNT(*) FROM information_schema.STATISTICS
              WHERE TABLE_SCHEMA = DATABASE()
                AND LOWER(TABLE_NAME) = LOWER('{table}')
                AND INDEX_NAME = '{indexName}');
            SET @sql := IF(@idx_exists = 0,
              'CREATE INDEX `{indexName}` ON `{table}` ({columns})',
              'SELECT 1');
            PREPARE stmt FROM @sql;
            EXECUTE stmt;
            DEALLOCATE PREPARE stmt;
            """;
    }
}
