-- LiteRestaurant: create tables/columns missing on databases that were set up
-- before these migrations ran (cloud runs with ApplyMigrationsOnStartup=false).
-- Idempotent and non-destructive (MariaDB 10.3+): safe to run more than once.
SET @OLD_FK = @@FOREIGN_KEY_CHECKS;
SET FOREIGN_KEY_CHECKS = 0;

ALTER TABLE `Employees` ADD COLUMN IF NOT EXISTS `IsActive` tinyint(1) NOT NULL DEFAULT 1;
ALTER TABLE `Employees` ADD COLUMN IF NOT EXISTS `HireDate` datetime(6) DEFAULT NULL;

CREATE TABLE IF NOT EXISTS `CardPaymentTransactions` (
  `Id` int(11) NOT NULL AUTO_INCREMENT,
  `PaymentDeviceId` int(11) NOT NULL,
  `CustomerOrderId` int(11) DEFAULT NULL,
  `Amount` decimal(18,2) NOT NULL,
  `TipAmount` decimal(18,2) NOT NULL,
  `CurrencyCode` varchar(10) NOT NULL,
  `Status` varchar(20) NOT NULL,
  `ResultCode` varchar(20) DEFAULT NULL,
  `Message` varchar(500) DEFAULT NULL,
  `RawResponse` longtext DEFAULT NULL,
  `AuthCode` varchar(50) DEFAULT NULL,
  `RefNo` varchar(100) DEFAULT NULL,
  `CardNo` varchar(50) DEFAULT NULL,
  `CardType` varchar(30) DEFAULT NULL,
  `IssuerName` varchar(100) DEFAULT NULL,
  `AcquirerName` varchar(100) DEFAULT NULL,
  `TerminalId` varchar(50) DEFAULT NULL,
  `MerchantId` varchar(50) DEFAULT NULL,
  `MerchantName` varchar(200) DEFAULT NULL,
  `VoucherNo` bigint(20) DEFAULT NULL,
  `BatchNo` bigint(20) DEFAULT NULL,
  `TransTime` varchar(30) DEFAULT NULL,
  `TotalAmount` varchar(50) DEFAULT NULL,
  `InsertByUserId` int(11) NOT NULL,
  `RequestedByUserId` int(11) NOT NULL,
  `InsertDate` datetime(6) NOT NULL,
  `UpdateDate` datetime(6) NOT NULL,
  `IsDeleted` tinyint(1) NOT NULL,
  PRIMARY KEY (`Id`),
  KEY `IX_CardPaymentTransactions_CustomerOrderId` (`CustomerOrderId`),
  KEY `IX_CardPaymentTransactions_InsertByUserId` (`InsertByUserId`),
  KEY `IX_CardPaymentTransactions_PaymentDeviceId` (`PaymentDeviceId`),
  KEY `IX_CardPaymentTransactions_RequestedByUserId` (`RequestedByUserId`),
  CONSTRAINT `FK_CardPaymentTransactions_CustomerOrders_CustomerOrderId` FOREIGN KEY (`CustomerOrderId`) REFERENCES `CustomerOrders` (`Id`) ON DELETE SET NULL,
  CONSTRAINT `FK_CardPaymentTransactions_PaymentDevices_PaymentDeviceId` FOREIGN KEY (`PaymentDeviceId`) REFERENCES `PaymentDevices` (`Id`),
  CONSTRAINT `FK_CardPaymentTransactions_Users_InsertByUserId` FOREIGN KEY (`InsertByUserId`) REFERENCES `Users` (`Id`),
  CONSTRAINT `FK_CardPaymentTransactions_Users_RequestedByUserId` FOREIGN KEY (`RequestedByUserId`) REFERENCES `Users` (`Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_general_ci;
CREATE TABLE IF NOT EXISTS `EmployeeAdvances` (
  `Id` int(11) NOT NULL AUTO_INCREMENT,
  `EmployeeId` int(11) NOT NULL,
  `Amount` decimal(18,2) NOT NULL,
  `RemainingAmount` decimal(18,2) NOT NULL,
  `Date` datetime(6) NOT NULL,
  `Notes` varchar(1000) DEFAULT NULL,
  `IsClosed` tinyint(1) NOT NULL,
  `InsertByUserId` int(11) NOT NULL,
  `InsertDate` datetime(6) NOT NULL,
  `UpdateDate` datetime(6) NOT NULL,
  `IsDeleted` tinyint(1) NOT NULL,
  PRIMARY KEY (`Id`),
  KEY `IX_EmployeeAdvances_EmployeeId` (`EmployeeId`),
  KEY `IX_EmployeeAdvances_InsertByUserId` (`InsertByUserId`),
  CONSTRAINT `FK_EmployeeAdvances_Employees_EmployeeId` FOREIGN KEY (`EmployeeId`) REFERENCES `Employees` (`Id`),
  CONSTRAINT `FK_EmployeeAdvances_Users_InsertByUserId` FOREIGN KEY (`InsertByUserId`) REFERENCES `Users` (`Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_general_ci;
CREATE TABLE IF NOT EXISTS `PaymentDevices` (
  `Id` int(11) NOT NULL AUTO_INCREMENT,
  `Name` varchar(200) NOT NULL,
  `BaseUrl` varchar(500) NOT NULL,
  `ConnectionType` varchar(20) NOT NULL,
  `ComPort` varchar(20) DEFAULT NULL,
  `WifiHost` varchar(200) DEFAULT NULL,
  `WifiPort` int(11) DEFAULT NULL,
  `WifiConfigJson` longtext DEFAULT NULL,
  `CloudConfigJson` longtext DEFAULT NULL,
  `IsDefault` tinyint(1) NOT NULL,
  `IsActive` tinyint(1) NOT NULL,
  `InsertByUserId` int(11) NOT NULL,
  `InsertDate` datetime(6) NOT NULL,
  `UpdateDate` datetime(6) NOT NULL,
  `IsDeleted` tinyint(1) NOT NULL,
  PRIMARY KEY (`Id`),
  KEY `IX_PaymentDevices_InsertByUserId` (`InsertByUserId`),
  CONSTRAINT `FK_PaymentDevices_Users_InsertByUserId` FOREIGN KEY (`InsertByUserId`) REFERENCES `Users` (`Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_general_ci;
CREATE TABLE IF NOT EXISTS `PayrollLines` (
  `Id` int(11) NOT NULL AUTO_INCREMENT,
  `PayrollRunId` int(11) NOT NULL,
  `EmployeeId` int(11) NOT NULL,
  `BaseSalarySnapshot` decimal(18,2) NOT NULL,
  `SalaryTypeSnapshot` int(11) NOT NULL,
  `WorkDays` decimal(18,2) NOT NULL,
  `BaseAmount` decimal(18,2) NOT NULL,
  `OvertimeAmount` decimal(18,2) NOT NULL,
  `DeductionAmount` decimal(18,2) NOT NULL,
  `AbsenceAmount` decimal(18,2) NOT NULL,
  `AdvanceDeducted` decimal(18,2) NOT NULL,
  `NetAmount` decimal(18,2) NOT NULL,
  `Notes` varchar(1000) DEFAULT NULL,
  `LinkedExpenseId` int(11) DEFAULT NULL,
  `InsertDate` datetime(6) NOT NULL,
  `UpdateDate` datetime(6) NOT NULL,
  `IsDeleted` tinyint(1) NOT NULL,
  `IsHandedOver` tinyint(1) NOT NULL DEFAULT 0,
  `HandedOverAt` datetime(6) DEFAULT NULL,
  `IsPaid` tinyint(1) NOT NULL DEFAULT 0,
  `PaidAt` datetime(6) DEFAULT NULL,
  PRIMARY KEY (`Id`),
  KEY `IX_PayrollLines_PayrollRunId` (`PayrollRunId`),
  KEY `IX_PayrollLines_EmployeeId` (`EmployeeId`),
  CONSTRAINT `FK_PayrollLines_Employees_EmployeeId` FOREIGN KEY (`EmployeeId`) REFERENCES `Employees` (`Id`),
  CONSTRAINT `FK_PayrollLines_PayrollRuns_PayrollRunId` FOREIGN KEY (`PayrollRunId`) REFERENCES `PayrollRuns` (`Id`) ON DELETE CASCADE
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_general_ci;
CREATE TABLE IF NOT EXISTS `PayrollRuns` (
  `Id` int(11) NOT NULL AUTO_INCREMENT,
  `Year` int(11) NOT NULL,
  `Month` int(11) NOT NULL,
  `Status` int(11) NOT NULL,
  `PeriodStart` datetime(6) NOT NULL,
  `PeriodEnd` datetime(6) NOT NULL,
  `ApprovedAt` datetime(6) DEFAULT NULL,
  `PaidAt` datetime(6) DEFAULT NULL,
  `Notes` varchar(1000) DEFAULT NULL,
  `InsertByUserId` int(11) NOT NULL,
  `InsertDate` datetime(6) NOT NULL,
  `UpdateDate` datetime(6) NOT NULL,
  `IsDeleted` tinyint(1) NOT NULL,
  PRIMARY KEY (`Id`),
  KEY `IX_PayrollRuns_InsertByUserId` (`InsertByUserId`),
  KEY `IX_PayrollRuns_Year_Month` (`Year`,`Month`),
  CONSTRAINT `FK_PayrollRuns_Users_InsertByUserId` FOREIGN KEY (`InsertByUserId`) REFERENCES `Users` (`Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_general_ci;
CREATE TABLE IF NOT EXISTS `SalaryAdjustments` (
  `Id` int(11) NOT NULL AUTO_INCREMENT,
  `EmployeeId` int(11) NOT NULL,
  `Type` int(11) NOT NULL,
  `Amount` decimal(18,2) NOT NULL,
  `AbsenceDays` decimal(18,2) NOT NULL,
  `Date` datetime(6) NOT NULL,
  `Notes` varchar(1000) DEFAULT NULL,
  `InsertByUserId` int(11) NOT NULL,
  `InsertDate` datetime(6) NOT NULL,
  `UpdateDate` datetime(6) NOT NULL,
  `IsDeleted` tinyint(1) NOT NULL,
  PRIMARY KEY (`Id`),
  KEY `IX_SalaryAdjustments_EmployeeId` (`EmployeeId`),
  KEY `IX_SalaryAdjustments_InsertByUserId` (`InsertByUserId`),
  CONSTRAINT `FK_SalaryAdjustments_Employees_EmployeeId` FOREIGN KEY (`EmployeeId`) REFERENCES `Employees` (`Id`),
  CONSTRAINT `FK_SalaryAdjustments_Users_InsertByUserId` FOREIGN KEY (`InsertByUserId`) REFERENCES `Users` (`Id`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_general_ci;
CREATE TABLE IF NOT EXISTS `SyncFileWatermarks` (
  `Id` int(11) NOT NULL AUTO_INCREMENT,
  `CommercialUserId` int(11) NOT NULL,
  `RelativePath` varchar(500) NOT NULL,
  `LastModifiedUtc` datetime(6) NOT NULL,
  `SyncedAt` datetime(6) NOT NULL,
  `InsertDate` datetime(6) NOT NULL,
  `UpdateDate` datetime(6) NOT NULL,
  `IsDeleted` tinyint(1) NOT NULL,
  PRIMARY KEY (`Id`),
  UNIQUE KEY `IX_SyncFileWatermarks_CommercialUserId_RelativePath` (`CommercialUserId`,`RelativePath`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_general_ci;
CREATE TABLE IF NOT EXISTS `SyncRuns` (
  `Id` int(11) NOT NULL AUTO_INCREMENT,
  `CommercialUserId` int(11) NOT NULL,
  `StartedAt` datetime(6) NOT NULL,
  `FinishedAt` datetime(6) DEFAULT NULL,
  `Status` varchar(20) NOT NULL,
  `Trigger` varchar(20) NOT NULL,
  `RecordsPushed` int(11) NOT NULL,
  `FilesPushed` int(11) NOT NULL,
  `ErrorMessage` varchar(2000) DEFAULT NULL,
  `InsertDate` datetime(6) NOT NULL,
  `UpdateDate` datetime(6) NOT NULL,
  `IsDeleted` tinyint(1) NOT NULL,
  `ArchiveFileName` varchar(260) DEFAULT NULL,
  `ArchiveSizeBytes` bigint(20) NOT NULL DEFAULT 0,
  PRIMARY KEY (`Id`),
  KEY `IX_SyncRuns_CommercialUserId_StartedAt` (`CommercialUserId`,`StartedAt`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_general_ci;
CREATE TABLE IF NOT EXISTS `SyncSettings` (
  `Id` int(11) NOT NULL AUTO_INCREMENT,
  `CommercialUserId` int(11) NOT NULL,
  `AutoSyncEnabled` tinyint(1) NOT NULL,
  `IntervalMinutes` int(11) NOT NULL,
  `InsertDate` datetime(6) NOT NULL,
  `UpdateDate` datetime(6) NOT NULL,
  `IsDeleted` tinyint(1) NOT NULL,
  PRIMARY KEY (`Id`),
  UNIQUE KEY `IX_SyncSettings_CommercialUserId` (`CommercialUserId`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_general_ci;
CREATE TABLE IF NOT EXISTS `SyncWatermarks` (
  `Id` int(11) NOT NULL AUTO_INCREMENT,
  `CommercialUserId` int(11) NOT NULL,
  `TableName` varchar(128) NOT NULL,
  `LastSyncedUpdateDate` datetime(6) NOT NULL,
  `InsertDate` datetime(6) NOT NULL,
  `UpdateDate` datetime(6) NOT NULL,
  `IsDeleted` tinyint(1) NOT NULL,
  PRIMARY KEY (`Id`),
  UNIQUE KEY `IX_SyncWatermarks_CommercialUserId_TableName` (`CommercialUserId`,`TableName`)
) ENGINE=InnoDB DEFAULT CHARSET=utf8mb4 COLLATE=utf8mb4_general_ci;

SET FOREIGN_KEY_CHECKS = @OLD_FK;
