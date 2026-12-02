BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    ALTER TABLE [customer_order_items] ADD [dimensions_captured_at_sale] bit NOT NULL DEFAULT CAST(0 AS bit);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    ALTER TABLE [customer_orders] ADD [channel] nvarchar(20) NOT NULL DEFAULT N'No registrado';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    ALTER TABLE [customer_order_items] ADD [category_id] uniqueidentifier NULL;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    ALTER TABLE [customer_order_items] ADD [category_name] nvarchar(120) NOT NULL DEFAULT N'';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    ALTER TABLE [customer_order_items] ADD [colors_json] nvarchar(2000) NOT NULL DEFAULT N'';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    ALTER TABLE [customer_order_items] ADD [material] nvarchar(80) NOT NULL DEFAULT N'';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    ALTER TABLE [customer_order_items] ADD [species] nvarchar(40) NOT NULL DEFAULT N'';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    ALTER TABLE [customer_order_items] ADD [style] nvarchar(40) NOT NULL DEFAULT N'';
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    EXEC(N'UPDATE i SET category_id = p.category_id, category_name = c.name,
        species = COALESCE(NULLIF(pet.species, N''''), p.species), material = p.material,
        colors_json = CASE WHEN ISJSON(p.colors_json) = 1 THEN p.colors_json ELSE N''[]'' END,
        style = p.style
    FROM customer_order_items i
    INNER JOIN base_products p ON p.id = i.product_id
    INNER JOIN product_categories c ON c.id = p.category_id
    LEFT JOIN pet_profiles pet ON pet.id = i.pet_id
    WHERE i.dimensions_captured_at_sale = 0;');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    CREATE TABLE [inventory_purchase_drafts] (
        [id] uniqueidentifier NOT NULL,
        [snapshot_id] uniqueidentifier NOT NULL,
        [product_id] uniqueidentifier NOT NULL,
        [created_by_user_id] uniqueidentifier NOT NULL,
        [product_name] nvarchar(160) NOT NULL,
        [quantity] int NOT NULL,
        [human_reviewed] bit NOT NULL,
        [validated_accuracy_percent] decimal(6,2) NULL,
        [created_at_utc] datetimeoffset NOT NULL,
        [status] nvarchar(40) NOT NULL,
        CONSTRAINT [PK_inventory_purchase_drafts] PRIMARY KEY ([id]),
        CONSTRAINT [FK_inventory_purchase_drafts_base_products_product_id] FOREIGN KEY ([product_id]) REFERENCES [base_products] ([id]) ON DELETE NO ACTION,
        CONSTRAINT [FK_inventory_purchase_drafts_users_created_by_user_id] FOREIGN KEY ([created_by_user_id]) REFERENCES [users] ([id]) ON DELETE NO ACTION
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    CREATE TABLE [recommendation_observations] (
        [id] uniqueidentifier NOT NULL,
        [batch_id] uniqueidentifier NOT NULL,
        [product_id] uniqueidentifier NOT NULL,
        [occurred_at_utc] datetimeoffset NOT NULL,
        [species] nvarchar(40) NOT NULL,
        [size] nvarchar(20) NOT NULL,
        [category_id] uniqueidentifier NOT NULL,
        [category_name] nvarchar(120) NOT NULL,
        [material] nvarchar(80) NOT NULL,
        [colors_json] nvarchar(2000) NOT NULL,
        [style] nvarchar(40) NOT NULL,
        [source] nvarchar(30) NOT NULL,
        [channel] nvarchar(20) NOT NULL,
        [customer_first_purchase_at_utc] datetimeoffset NULL,
        CONSTRAINT [PK_recommendation_observations] PRIMARY KEY ([id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    CREATE INDEX [IX_customer_orders_created_at_utc_channel_status] ON [customer_orders] ([created_at_utc], [channel], [status]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    CREATE INDEX [IX_inventory_purchase_drafts_created_by_user_id] ON [inventory_purchase_drafts] ([created_by_user_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    CREATE INDEX [IX_inventory_purchase_drafts_product_id] ON [inventory_purchase_drafts] ([product_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    CREATE UNIQUE INDEX [IX_inventory_purchase_drafts_snapshot_id_product_id] ON [inventory_purchase_drafts] ([snapshot_id], [product_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    CREATE UNIQUE INDEX [IX_recommendation_observations_batch_id_product_id] ON [recommendation_observations] ([batch_id], [product_id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    CREATE INDEX [IX_recommendation_observations_occurred_at_utc_species] ON [recommendation_observations] ([occurred_at_utc], [species]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261201215404_AnalyticsAndSafeRecommendations'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261201215404_AnalyticsAndSafeRecommendations', N'10.0.9');
END;

COMMIT;
GO

