BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    DECLARE @var nvarchar(max);
    SELECT @var = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[security_events]') AND [c].[name] = N'before_json');
    IF @var IS NOT NULL EXEC(N'ALTER TABLE [security_events] DROP CONSTRAINT ' + @var + ';');
    ALTER TABLE [security_events] ALTER COLUMN [before_json] nvarchar(max) NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    DECLARE @var1 nvarchar(max);
    SELECT @var1 = QUOTENAME([d].[name])
    FROM [sys].[default_constraints] [d]
    INNER JOIN [sys].[columns] [c] ON [d].[parent_column_id] = [c].[column_id] AND [d].[parent_object_id] = [c].[object_id]
    WHERE ([d].[parent_object_id] = OBJECT_ID(N'[security_events]') AND [c].[name] = N'after_json');
    IF @var1 IS NOT NULL EXEC(N'ALTER TABLE [security_events] DROP CONSTRAINT ' + @var1 + ';');
    ALTER TABLE [security_events] ALTER COLUMN [after_json] nvarchar(max) NOT NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    ALTER TABLE [suppliers] ADD [address] nvarchar(500) NOT NULL DEFAULT N'';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    ALTER TABLE [suppliers] ADD [revision] uniqueidentifier NOT NULL DEFAULT '00000000-0000-0000-0000-000000000000';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    ALTER TABLE [base_products] ADD [last_inventory_movement_at_utc] datetimeoffset NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    EXEC(N'UPDATE [suppliers] SET [revision] = NEWID() WHERE [revision] = ''00000000-0000-0000-0000-000000000000'';');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    CREATE TABLE [demand_projections] (
        [id] uniqueidentifier NOT NULL,
        [product_id] uniqueidentifier NOT NULL,
        [product_revision] uniqueidentifier NOT NULL,
        [owner_user_id] uniqueidentifier NOT NULL,
        [session_id] uniqueidentifier NOT NULL,
        [generated_at_utc] datetimeoffset NOT NULL,
        [horizon_days] int NOT NULL,
        [available_stock] int NOT NULL,
        [result_json] nvarchar(max) NOT NULL,
        CONSTRAINT [PK_demand_projections] PRIMARY KEY ([id]),
        CONSTRAINT [FK_demand_projections_base_products_product_id] FOREIGN KEY ([product_id]) REFERENCES [base_products] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    CREATE TABLE [inventory_movements] (
        [id] uniqueidentifier NOT NULL,
        [product_id] uniqueidentifier NOT NULL,
        [request_id] uniqueidentifier NULL,
        [fingerprint] varchar(64) NOT NULL,
        [sku] nvarchar(40) NOT NULL,
        [product_name] nvarchar(160) NOT NULL,
        [type] nvarchar(30) NOT NULL,
        [quantity] int NOT NULL,
        [balance_before] int NOT NULL,
        [balance_after] int NOT NULL,
        [reason] nvarchar(500) NOT NULL,
        [observation] nvarchar(1000) NOT NULL,
        [occurred_at_utc] datetimeoffset NOT NULL,
        [responsible_user_id] uniqueidentifier NULL,
        [responsible_name] nvarchar(160) NOT NULL,
        [responsible_role] nvarchar(30) NOT NULL,
        CONSTRAINT [PK_inventory_movements] PRIMARY KEY ([id]),
        CONSTRAINT [CK_inventory_movements_balances] CHECK ([balance_before] >= 0 AND [balance_after] >= 0 AND [quantity] >= 0),
        CONSTRAINT [FK_inventory_movements_base_products_product_id] FOREIGN KEY ([product_id]) REFERENCES [base_products] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    CREATE TABLE [purchase_orders] (
        [id] uniqueidentifier NOT NULL,
        [revision] uniqueidentifier NOT NULL,
        [request_id] uniqueidentifier NOT NULL,
        [fingerprint] varchar(64) NOT NULL,
        [number] varchar(40) NOT NULL,
        [supplier_id] uniqueidentifier NOT NULL,
        [supplier_snapshot_json] nvarchar(max) NOT NULL,
        [status] nvarchar(30) NOT NULL,
        [expected_date] date NOT NULL,
        [total] decimal(18,2) NOT NULL,
        [created_by_user_id] uniqueidentifier NOT NULL,
        [created_by_name] nvarchar(160) NOT NULL,
        [created_at_utc] datetimeoffset NOT NULL,
        [updated_at_utc] datetimeoffset NOT NULL,
        [cancellation_reason] nvarchar(500) NOT NULL,
        [source_forecast_id] uniqueidentifier NULL,
        [human_reviewed] bit NOT NULL,
        CONSTRAINT [PK_purchase_orders] PRIMARY KEY ([id]),
        CONSTRAINT [FK_purchase_orders_suppliers_supplier_id] FOREIGN KEY ([supplier_id]) REFERENCES [suppliers] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_purchase_orders_users_created_by_user_id] FOREIGN KEY ([created_by_user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    CREATE TABLE [purchase_order_lines] (
        [id] uniqueidentifier NOT NULL,
        [purchase_order_id] uniqueidentifier NOT NULL,
        [product_id] uniqueidentifier NOT NULL,
        [sku] nvarchar(40) NOT NULL,
        [product_name] nvarchar(160) NOT NULL,
        [quantity] int NOT NULL,
        [unit_cost] decimal(18,2) NOT NULL,
        [received_quantity] int NOT NULL,
        CONSTRAINT [PK_purchase_order_lines] PRIMARY KEY ([id]),
        CONSTRAINT [CK_purchase_lines_quantities] CHECK ([quantity] > 0 AND [unit_cost] >= 0 AND [received_quantity] >= 0 AND [received_quantity] <= [quantity]),
        CONSTRAINT [FK_purchase_order_lines_base_products_product_id] FOREIGN KEY ([product_id]) REFERENCES [base_products] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_purchase_order_lines_purchase_orders_purchase_order_id] FOREIGN KEY ([purchase_order_id]) REFERENCES [purchase_orders] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    EXEC(N'ALTER TABLE [base_products] ADD CONSTRAINT [CK_base_products_stock_nonnegative] CHECK ([stock_quantity] >= 0)');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    CREATE INDEX [IX_demand_projections_product_id_generated_at_utc] ON [demand_projections] ([product_id], [generated_at_utc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    CREATE INDEX [IX_inventory_movements_product_id_occurred_at_utc] ON [inventory_movements] ([product_id], [occurred_at_utc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_inventory_movements_responsible_user_id_request_id] ON [inventory_movements] ([responsible_user_id], [request_id]) WHERE [request_id] IS NOT NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    CREATE INDEX [IX_purchase_order_lines_product_id] ON [purchase_order_lines] ([product_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    CREATE UNIQUE INDEX [IX_purchase_order_lines_purchase_order_id_product_id] ON [purchase_order_lines] ([purchase_order_id], [product_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    CREATE UNIQUE INDEX [IX_purchase_orders_created_by_user_id_request_id] ON [purchase_orders] ([created_by_user_id], [request_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    CREATE UNIQUE INDEX [IX_purchase_orders_number] ON [purchase_orders] ([number]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    CREATE INDEX [IX_purchase_orders_supplier_id_status] ON [purchase_orders] ([supplier_id], [status]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201234538_SupplierInventoryAndPurchasing'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261201234538_SupplierInventoryAndPurchasing', N'10.0.9');
END;

COMMIT;
GO

