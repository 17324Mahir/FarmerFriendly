-- Run with the VM's SQL administrator. Apply the EF migrations, then run this
-- again to install the grants for the Identity tables that now exist.
USE [master];
GO
IF DB_ID(N'HarvestBridge') IS NULL
    EXEC(N'CREATE DATABASE [HarvestBridge]');
GO

USE [HarvestBridge];
SET XACT_ABORT ON;

IF DB_NAME() <> N'HarvestBridge'
    THROW 50001, 'Connect to HarvestBridge before applying permissions.', 1;

BEGIN TRANSACTION;

IF DATABASE_PRINCIPAL_ID(N'HarvestBridgeMigration') IS NULL
    CREATE ROLE [HarvestBridgeMigration] AUTHORIZATION [dbo];
IF DATABASE_PRINCIPAL_ID(N'HarvestBridgeRuntime') IS NULL
    CREATE ROLE [HarvestBridgeRuntime] AUTHORIZATION [dbo];
IF DATABASE_PRINCIPAL_ID(N'HarvestBridgeProvisioner') IS NULL
    CREATE ROLE [HarvestBridgeProvisioner] AUTHORIZATION [dbo];

-- dbo contains EF's migration history. The other schemas belong to the application modules.
GRANT CREATE TABLE TO [HarvestBridgeMigration];
GRANT ALTER, REFERENCES, SELECT, INSERT, UPDATE, DELETE ON SCHEMA::[dbo] TO [HarvestBridgeMigration];

DECLARE @schema sysname;
DECLARE @permissions nvarchar(max);
DECLARE modules CURSOR LOCAL FAST_FORWARD FOR
    SELECT SchemaName FROM (VALUES
        (N'identity'), (N'sales'), (N'market'), (N'logistics'), (N'tracking'), (N'settlement')
    ) AS ModuleSchemas(SchemaName);

OPEN modules;
FETCH NEXT FROM modules INTO @schema;
WHILE @@FETCH_STATUS = 0
BEGIN
    IF SCHEMA_ID(@schema) IS NULL
    BEGIN
        SET @permissions = N'CREATE SCHEMA ' + QUOTENAME(@schema) + N' AUTHORIZATION [dbo];';
        EXEC sys.sp_executesql @permissions;
    END;

    SET @permissions = N'GRANT ALTER, REFERENCES, SELECT, INSERT, UPDATE, DELETE ON SCHEMA::'
        + QUOTENAME(@schema) + N' TO [HarvestBridgeMigration];';
    EXEC sys.sp_executesql @permissions;

    IF @schema <> N'identity'
    BEGIN
        SET @permissions = N'GRANT SELECT, INSERT, UPDATE, DELETE ON SCHEMA::'
            + QUOTENAME(@schema) + N' TO [HarvestBridgeRuntime];';
        EXEC sys.sp_executesql @permissions;
    END;

    FETCH NEXT FROM modules INTO @schema;
END;
CLOSE modules;
DEALLOCATE modules;

GRANT SELECT ON SCHEMA::[identity] TO [HarvestBridgeRuntime];
GRANT SELECT ON SCHEMA::[identity] TO [HarvestBridgeProvisioner];

IF OBJECT_ID(N'identity.Users', N'U') IS NOT NULL
BEGIN
    GRANT INSERT, UPDATE ON OBJECT::[identity].[Users] TO [HarvestBridgeRuntime];
    GRANT INSERT, UPDATE ON OBJECT::[identity].[Users] TO [HarvestBridgeProvisioner];
END;

IF OBJECT_ID(N'identity.UserRoles', N'U') IS NOT NULL
BEGIN
    GRANT INSERT ON OBJECT::[identity].[UserRoles] TO [HarvestBridgeRuntime];
    GRANT INSERT ON OBJECT::[identity].[UserRoles] TO [HarvestBridgeProvisioner];
END;

IF OBJECT_ID(N'dbo.__EFMigrationsHistory', N'U') IS NOT NULL
    GRANT SELECT ON OBJECT::[dbo].[__EFMigrationsHistory] TO [HarvestBridgeRuntime];

COMMIT TRANSACTION;
