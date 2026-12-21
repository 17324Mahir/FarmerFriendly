BEGIN TRANSACTION;
IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    IF SCHEMA_ID(N'logistics') IS NULL EXEC(N'CREATE SCHEMA [logistics];');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    IF SCHEMA_ID(N'tracking') IS NULL EXEC(N'CREATE SCHEMA [tracking];');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE TABLE [logistics].[Providers] (
        [Id] bigint NOT NULL IDENTITY,
        [CooperativeId] int NOT NULL,
        [Kind] varchar(24) NOT NULL,
        [Name] nvarchar(100) NOT NULL,
        [IsActive] bit NOT NULL,
        CONSTRAINT [PK_Providers] PRIMARY KEY ([Id]),
        CONSTRAINT [AK_Providers_Id_Kind] UNIQUE ([Id], [Kind]),
        CONSTRAINT [CK_Providers_Kind] CHECK ([Kind] IN ('Transport','Storage')),
        CONSTRAINT [CK_Providers_Name] CHECK (LTRIM(RTRIM([Name])) <> ''),
        CONSTRAINT [FK_Providers_Cooperatives_CooperativeId] FOREIGN KEY ([CooperativeId]) REFERENCES [identity].[Cooperatives] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE TABLE [logistics].[Bays] (
        [Id] bigint NOT NULL IDENTITY,
        [ProviderId] bigint NOT NULL,
        [ProviderKind] varchar(24) NOT NULL DEFAULT 'Storage',
        [Code] nvarchar(40) NOT NULL,
        [Location] nvarchar(160) NOT NULL,
        [IsActive] bit NOT NULL,
        [Version] rowversion NOT NULL,
        CONSTRAINT [PK_Bays] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_Bays_Code] CHECK (LTRIM(RTRIM([Code])) <> ''),
        CONSTRAINT [CK_Bays_Location] CHECK (LTRIM(RTRIM([Location])) <> ''),
        CONSTRAINT [CK_Bays_ProviderKind] CHECK ([ProviderKind] = 'Storage'),
        CONSTRAINT [FK_Bays_Providers_ProviderId_ProviderKind] FOREIGN KEY ([ProviderId], [ProviderKind]) REFERENCES [logistics].[Providers] ([Id], [Kind])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE TABLE [logistics].[ProviderStaff] (
        [ProviderId] bigint NOT NULL,
        [UserId] int NOT NULL,
        CONSTRAINT [PK_ProviderStaff] PRIMARY KEY ([ProviderId], [UserId]),
        CONSTRAINT [FK_ProviderStaff_Providers_ProviderId] FOREIGN KEY ([ProviderId]) REFERENCES [logistics].[Providers] ([Id]),
        CONSTRAINT [FK_ProviderStaff_Users_UserId] FOREIGN KEY ([UserId]) REFERENCES [identity].[Users] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE TABLE [logistics].[StorageProfiles] (
        [Id] bigint NOT NULL IDENTITY,
        [ProviderId] bigint NOT NULL,
        [ProviderKind] varchar(24) NOT NULL DEFAULT 'Storage',
        [CropId] bigint NOT NULL,
        [ProfileCode] varchar(40) NOT NULL,
        [Revision] int NOT NULL,
        [FactoryKind] varchar(24) NOT NULL,
        CONSTRAINT [PK_StorageProfiles] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_StorageProfiles_Code] CHECK (LTRIM(RTRIM([ProfileCode])) <> ''),
        CONSTRAINT [CK_StorageProfiles_Factory] CHECK ([FactoryKind] IN ('VentilatedCrates','CoveredDry')),
        CONSTRAINT [CK_StorageProfiles_ProviderKind] CHECK ([ProviderKind] = 'Storage'),
        CONSTRAINT [CK_StorageProfiles_Revision] CHECK ([Revision] > 0),
        CONSTRAINT [FK_StorageProfiles_Crops_CropId] FOREIGN KEY ([CropId]) REFERENCES [market].[Crops] ([Id]),
        CONSTRAINT [FK_StorageProfiles_Providers_ProviderId_ProviderKind] FOREIGN KEY ([ProviderId], [ProviderKind]) REFERENCES [logistics].[Providers] ([Id], [Kind])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE TABLE [logistics].[Vehicles] (
        [Id] bigint NOT NULL IDENTITY,
        [ProviderId] bigint NOT NULL,
        [ProviderKind] varchar(24) NOT NULL DEFAULT 'Transport',
        [Registration] nvarchar(32) NOT NULL,
        [RatedGrossG] bigint NOT NULL,
        [RatedCrates] int NOT NULL,
        [Version] rowversion NOT NULL,
        CONSTRAINT [PK_Vehicles] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_Vehicles_ProviderKind] CHECK ([ProviderKind] = 'Transport'),
        CONSTRAINT [CK_Vehicles_RatedCapacity] CHECK ([RatedGrossG] > 0 AND [RatedCrates] > 0),
        CONSTRAINT [CK_Vehicles_Registration] CHECK (LTRIM(RTRIM([Registration])) <> ''),
        CONSTRAINT [FK_Vehicles_Providers_ProviderId_ProviderKind] FOREIGN KEY ([ProviderId], [ProviderKind]) REFERENCES [logistics].[Providers] ([Id], [Kind])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE TABLE [logistics].[BayDays] (
        [Id] bigint NOT NULL IDENTITY,
        [BayId] bigint NOT NULL,
        [LocalDate] date NOT NULL,
        [ProfileId] bigint NOT NULL,
        [MaxGrossG] bigint NOT NULL,
        [MaxCrates] int NOT NULL,
        [UsedGrossG] bigint NOT NULL,
        [UsedCrates] int NOT NULL,
        [Version] rowversion NOT NULL,
        CONSTRAINT [PK_BayDays] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_BayDays_Capacity] CHECK ([MaxGrossG] > 0 AND [MaxCrates] > 0 AND [UsedGrossG] >= 0 AND [UsedGrossG] <= [MaxGrossG] AND [UsedCrates] >= 0 AND [UsedCrates] <= [MaxCrates]),
        CONSTRAINT [FK_BayDays_Bays_BayId] FOREIGN KEY ([BayId]) REFERENCES [logistics].[Bays] ([Id]),
        CONSTRAINT [FK_BayDays_StorageProfiles_ProfileId] FOREIGN KEY ([ProfileId]) REFERENCES [logistics].[StorageProfiles] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE TABLE [logistics].[HandlingEvents] (
        [Id] bigint NOT NULL IDENTITY,
        [OrderLineId] bigint NOT NULL,
        [Kind] varchar(24) NOT NULL,
        [ActorId] int NOT NULL,
        [AtUtc] datetime2(3) NOT NULL,
        [DispatchedNetG] bigint NULL,
        [ProfileId] bigint NULL,
        [ChecklistEvidence] nvarchar(2000) NULL,
        CONSTRAINT [PK_HandlingEvents] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_HandlingEvents_Dispatch] CHECK (([Kind] = 'Dispatched' AND [DispatchedNetG] IS NOT NULL AND [DispatchedNetG] > 0) OR ([Kind] <> 'Dispatched' AND [DispatchedNetG] IS NULL)),
        CONSTRAINT [CK_HandlingEvents_Intake] CHECK ([Kind] <> 'InStorage' OR ([ProfileId] IS NOT NULL AND [ChecklistEvidence] IS NOT NULL AND LTRIM(RTRIM([ChecklistEvidence])) <> '')),
        CONSTRAINT [CK_HandlingEvents_Kind] CHECK ([Kind] IN ('Collected','InStorage','StorageReleased','Returned','Dispatched','Received')),
        CONSTRAINT [FK_HandlingEvents_OrderLines_OrderLineId] FOREIGN KEY ([OrderLineId]) REFERENCES [sales].[OrderLines] ([Id]),
        CONSTRAINT [FK_HandlingEvents_StorageProfiles_ProfileId] FOREIGN KEY ([ProfileId]) REFERENCES [logistics].[StorageProfiles] ([Id]),
        CONSTRAINT [FK_HandlingEvents_Users_ActorId] FOREIGN KEY ([ActorId]) REFERENCES [identity].[Users] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE TABLE [logistics].[Trips] (
        [Id] bigint NOT NULL IDENTITY,
        [VehicleId] bigint NOT NULL,
        [CoordinatorId] int NOT NULL,
        [DriverId] int NULL,
        [DriverAssignmentRevision] int NOT NULL,
        [Destination] nvarchar(240) NOT NULL,
        [PickupFromUtc] datetime2(3) NOT NULL,
        [PickupToUtc] datetime2(3) NOT NULL,
        [DeliverFromUtc] datetime2(3) NOT NULL,
        [DeliverToUtc] datetime2(3) NOT NULL,
        [MaxGrossG] bigint NOT NULL,
        [MaxCrates] int NOT NULL,
        [UsedGrossG] bigint NOT NULL,
        [UsedCrates] int NOT NULL,
        [FareBudgetBdt] decimal(19,2) NOT NULL,
        [CommittedFareBdt] decimal(19,2) NOT NULL,
        [Status] varchar(24) NOT NULL,
        [DispatchedAtUtc] datetime2(3) NULL,
        [CompletedAtUtc] datetime2(3) NULL,
        [CancelledAtUtc] datetime2(3) NULL,
        [CancellationReason] nvarchar(500) NULL,
        [Version] rowversion NOT NULL,
        CONSTRAINT [PK_Trips] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_Trips_Capacity] CHECK ([MaxGrossG] > 0 AND [MaxCrates] > 0 AND [UsedGrossG] >= 0 AND [UsedGrossG] <= [MaxGrossG] AND [UsedCrates] >= 0 AND [UsedCrates] <= [MaxCrates]),
        CONSTRAINT [CK_Trips_Destination] CHECK (LTRIM(RTRIM([Destination])) <> ''),
        CONSTRAINT [CK_Trips_DriverRevision] CHECK ([DriverAssignmentRevision] > 0),
        CONSTRAINT [CK_Trips_Fare] CHECK ([FareBudgetBdt] >= 0 AND [CommittedFareBdt] >= 0 AND [CommittedFareBdt] <= [FareBudgetBdt]),
        CONSTRAINT [CK_Trips_State] CHECK ([Status] IN ('Open','Dispatched','Completed','Cancelled')),
        CONSTRAINT [CK_Trips_Windows] CHECK ([PickupFromUtc] < [PickupToUtc] AND [DeliverFromUtc] < [DeliverToUtc] AND [PickupFromUtc] < [DeliverToUtc]),
        CONSTRAINT [FK_Trips_Users_CoordinatorId] FOREIGN KEY ([CoordinatorId]) REFERENCES [identity].[Users] ([Id]),
        CONSTRAINT [FK_Trips_Users_DriverId] FOREIGN KEY ([DriverId]) REFERENCES [identity].[Users] ([Id]),
        CONSTRAINT [FK_Trips_Vehicles_VehicleId] FOREIGN KEY ([VehicleId]) REFERENCES [logistics].[Vehicles] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE TABLE [logistics].[StorageReservations] (
        [Id] bigint NOT NULL IDENTITY,
        [OrderLineId] bigint NOT NULL,
        [BayDayId] bigint NOT NULL,
        [ProfileId] bigint NOT NULL,
        [GrossG] bigint NOT NULL,
        [Crates] int NOT NULL,
        [State] varchar(24) NOT NULL,
        [Version] rowversion NOT NULL,
        CONSTRAINT [PK_StorageReservations] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_StorageReservations_Load] CHECK ([GrossG] > 0 AND [Crates] > 0),
        CONSTRAINT [CK_StorageReservations_State] CHECK ([State] IN ('Held','Occupied','Released')),
        CONSTRAINT [FK_StorageReservations_BayDays_BayDayId] FOREIGN KEY ([BayDayId]) REFERENCES [logistics].[BayDays] ([Id]),
        CONSTRAINT [FK_StorageReservations_OrderLines_OrderLineId] FOREIGN KEY ([OrderLineId]) REFERENCES [sales].[OrderLines] ([Id]),
        CONSTRAINT [FK_StorageReservations_StorageProfiles_ProfileId] FOREIGN KEY ([ProfileId]) REFERENCES [logistics].[StorageProfiles] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE TABLE [logistics].[FareOffers] (
        [Id] bigint NOT NULL IDENTITY,
        [TripId] bigint NOT NULL,
        [PlanId] bigint NOT NULL,
        [Revision] int NOT NULL,
        [AmountBdt] decimal(19,2) NOT NULL,
        [ApprovedBy] int NOT NULL,
        [ApprovedAtUtc] datetime2(3) NOT NULL,
        CONSTRAINT [PK_FareOffers] PRIMARY KEY ([Id]),
        CONSTRAINT [AK_FareOffers_Id_TripId] UNIQUE ([Id], [TripId]),
        CONSTRAINT [CK_FareOffers_Amount] CHECK ([AmountBdt] >= 0),
        CONSTRAINT [CK_FareOffers_Revision] CHECK ([Revision] > 0),
        CONSTRAINT [FK_FareOffers_Plans_PlanId] FOREIGN KEY ([PlanId]) REFERENCES [sales].[Plans] ([Id]),
        CONSTRAINT [FK_FareOffers_Trips_TripId] FOREIGN KEY ([TripId]) REFERENCES [logistics].[Trips] ([Id]),
        CONSTRAINT [FK_FareOffers_Users_ApprovedBy] FOREIGN KEY ([ApprovedBy]) REFERENCES [identity].[Users] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE TABLE [tracking].[Sessions] (
        [Id] bigint NOT NULL IDENTITY,
        [TripId] bigint NOT NULL,
        [DriverId] int NOT NULL,
        [DriverAssignmentRevision] int NOT NULL,
        [StartedAtUtc] datetime2(3) NOT NULL,
        [EndedAtUtc] datetime2(3) NULL,
        [EndReason] varchar(64) NULL,
        [Version] rowversion NOT NULL,
        CONSTRAINT [PK_Sessions] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_TrackingSessions_Assignment] CHECK ([DriverAssignmentRevision] > 0),
        CONSTRAINT [CK_TrackingSessions_End] CHECK (([EndedAtUtc] IS NULL AND [EndReason] IS NULL) OR ([EndedAtUtc] IS NOT NULL AND [EndedAtUtc] >= [StartedAtUtc] AND [EndReason] IS NOT NULL AND LTRIM(RTRIM([EndReason])) <> '')),
        CONSTRAINT [FK_Sessions_Trips_TripId] FOREIGN KEY ([TripId]) REFERENCES [logistics].[Trips] ([Id]),
        CONSTRAINT [FK_Sessions_Users_DriverId] FOREIGN KEY ([DriverId]) REFERENCES [identity].[Users] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE TABLE [logistics].[TripReservations] (
        [Id] bigint NOT NULL IDENTITY,
        [TripId] bigint NOT NULL,
        [OrderLineId] bigint NOT NULL,
        [FareOfferId] bigint NOT NULL,
        [GrossG] bigint NOT NULL,
        [Crates] int NOT NULL,
        [FreightShareBdt] decimal(19,2) NOT NULL,
        [State] varchar(24) NOT NULL,
        [Version] rowversion NOT NULL,
        CONSTRAINT [PK_TripReservations] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_TripReservations_Freight] CHECK ([FreightShareBdt] >= 0),
        CONSTRAINT [CK_TripReservations_Load] CHECK ([GrossG] > 0 AND [Crates] > 0),
        CONSTRAINT [CK_TripReservations_State] CHECK ([State] IN ('Held','Collected','Dispatched','Released','Received')),
        CONSTRAINT [FK_TripReservations_FareOffers_FareOfferId_TripId] FOREIGN KEY ([FareOfferId], [TripId]) REFERENCES [logistics].[FareOffers] ([Id], [TripId]),
        CONSTRAINT [FK_TripReservations_OrderLines_OrderLineId] FOREIGN KEY ([OrderLineId]) REFERENCES [sales].[OrderLines] ([Id]),
        CONSTRAINT [FK_TripReservations_Trips_TripId] FOREIGN KEY ([TripId]) REFERENCES [logistics].[Trips] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE TABLE [tracking].[Samples] (
        [Id] bigint NOT NULL IDENTITY,
        [SessionId] bigint NOT NULL,
        [SampleId] uniqueidentifier NOT NULL,
        [CapturedAtUtc] datetime2(3) NOT NULL,
        [ReceivedAtUtc] datetime2(3) NOT NULL,
        [Latitude] decimal(9,6) NOT NULL,
        [Longitude] decimal(9,6) NOT NULL,
        [AccuracyM] decimal(10,2) NOT NULL,
        CONSTRAINT [PK_Samples] PRIMARY KEY ([Id]),
        CONSTRAINT [CK_TrackingSamples_Accuracy] CHECK ([AccuracyM] >= 0),
        CONSTRAINT [CK_TrackingSamples_Latitude] CHECK ([Latitude] >= -90 AND [Latitude] <= 90),
        CONSTRAINT [CK_TrackingSamples_Longitude] CHECK ([Longitude] >= -180 AND [Longitude] <= 180),
        CONSTRAINT [FK_Samples_Sessions_SessionId] FOREIGN KEY ([SessionId]) REFERENCES [tracking].[Sessions] ([Id])
    );
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'CooperativeId', N'IsActive', N'Kind', N'Name') AND [object_id] = OBJECT_ID(N'[logistics].[Providers]'))
        SET IDENTITY_INSERT [logistics].[Providers] ON;
    EXEC(N'INSERT INTO [logistics].[Providers] ([Id], [CooperativeId], [IsActive], [Kind], [Name])
    VALUES (CAST(1 AS bigint), 1, CAST(1 AS bit), ''Transport'', N''Pilot Transport A''),
    (CAST(2 AS bigint), 1, CAST(1 AS bit), ''Transport'', N''Pilot Transport B''),
    (CAST(3 AS bigint), 1, CAST(1 AS bit), ''Storage'', N''Pilot Storage A''),
    (CAST(4 AS bigint), 1, CAST(1 AS bit), ''Storage'', N''Pilot Storage B'')');
    IF EXISTS (SELECT * FROM [sys].[identity_columns] WHERE [name] IN (N'Id', N'CooperativeId', N'IsActive', N'Kind', N'Name') AND [object_id] = OBJECT_ID(N'[logistics].[Providers]'))
        SET IDENTITY_INSERT [logistics].[Providers] OFF;
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE UNIQUE INDEX [IX_BayDays_BayId_LocalDate] ON [logistics].[BayDays] ([BayId], [LocalDate]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_BayDays_LocalDate_BayId] ON [logistics].[BayDays] ([LocalDate], [BayId]) INCLUDE ([ProfileId], [MaxGrossG], [UsedGrossG], [MaxCrates], [UsedCrates]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_BayDays_ProfileId] ON [logistics].[BayDays] ([ProfileId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Bays_ProviderId_Code] ON [logistics].[Bays] ([ProviderId], [Code]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_Bays_ProviderId_ProviderKind] ON [logistics].[Bays] ([ProviderId], [ProviderKind]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_FareOffers_ApprovedBy] ON [logistics].[FareOffers] ([ApprovedBy]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE UNIQUE INDEX [IX_FareOffers_PlanId_Revision] ON [logistics].[FareOffers] ([PlanId], [Revision]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_FareOffers_TripId] ON [logistics].[FareOffers] ([TripId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_HandlingEvents_ActorId] ON [logistics].[HandlingEvents] ([ActorId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_HandlingEvents_OrderLineId_AtUtc_Id] ON [logistics].[HandlingEvents] ([OrderLineId], [AtUtc], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE UNIQUE INDEX [IX_HandlingEvents_OrderLineId_Kind] ON [logistics].[HandlingEvents] ([OrderLineId], [Kind]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_HandlingEvents_ProfileId] ON [logistics].[HandlingEvents] ([ProfileId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Providers_CooperativeId_Kind_Name] ON [logistics].[Providers] ([CooperativeId], [Kind], [Name]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_ProviderStaff_UserId_ProviderId] ON [logistics].[ProviderStaff] ([UserId], [ProviderId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_Samples_SessionId_CapturedAtUtc_Id] ON [tracking].[Samples] ([SessionId], [CapturedAtUtc] DESC, [Id]) INCLUDE ([Latitude], [Longitude], [AccuracyM], [ReceivedAtUtc]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Samples_SessionId_SampleId] ON [tracking].[Samples] ([SessionId], [SampleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_Sessions_DriverId] ON [tracking].[Sessions] ([DriverId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    EXEC(N'CREATE UNIQUE INDEX [IX_Sessions_TripId] ON [tracking].[Sessions] ([TripId]) WHERE [EndedAtUtc] IS NULL');
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_Sessions_TripId_DriverAssignmentRevision_StartedAtUtc] ON [tracking].[Sessions] ([TripId], [DriverAssignmentRevision], [StartedAtUtc] DESC);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_StorageProfiles_CropId] ON [logistics].[StorageProfiles] ([CropId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE UNIQUE INDEX [IX_StorageProfiles_ProviderId_ProfileCode_Revision] ON [logistics].[StorageProfiles] ([ProviderId], [ProfileCode], [Revision]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_StorageProfiles_ProviderId_ProviderKind] ON [logistics].[StorageProfiles] ([ProviderId], [ProviderKind]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_StorageReservations_BayDayId_State_OrderLineId] ON [logistics].[StorageReservations] ([BayDayId], [State], [OrderLineId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE UNIQUE INDEX [IX_StorageReservations_OrderLineId_BayDayId] ON [logistics].[StorageReservations] ([OrderLineId], [BayDayId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_StorageReservations_ProfileId] ON [logistics].[StorageReservations] ([ProfileId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_TripReservations_FareOfferId_TripId] ON [logistics].[TripReservations] ([FareOfferId], [TripId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE UNIQUE INDEX [IX_TripReservations_OrderLineId] ON [logistics].[TripReservations] ([OrderLineId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_TripReservations_TripId_State_OrderLineId] ON [logistics].[TripReservations] ([TripId], [State], [OrderLineId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_Trips_CoordinatorId_Status_Id] ON [logistics].[Trips] ([CoordinatorId], [Status], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_Trips_Destination_Status_DeliverFromUtc] ON [logistics].[Trips] ([Destination], [Status], [DeliverFromUtc]) INCLUDE ([PickupFromUtc], [PickupToUtc], [DeliverToUtc], [MaxGrossG], [UsedGrossG], [MaxCrates], [UsedCrates], [FareBudgetBdt], [CommittedFareBdt]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_Trips_DriverId_Status_Id] ON [logistics].[Trips] ([DriverId], [Status], [Id]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_Trips_VehicleId] ON [logistics].[Trips] ([VehicleId]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE INDEX [IX_Vehicles_ProviderId_ProviderKind] ON [logistics].[Vehicles] ([ProviderId], [ProviderKind]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    CREATE UNIQUE INDEX [IX_Vehicles_ProviderId_Registration] ON [logistics].[Vehicles] ([ProviderId], [Registration]);
END;

IF NOT EXISTS (
    SELECT * FROM [__EFMigrationsHistory]
    WHERE [MigrationId] = N'20261220223219_LogisticsTracking'
)
BEGIN
    INSERT INTO [__EFMigrationsHistory] ([MigrationId], [ProductVersion])
    VALUES (N'20261220223219_LogisticsTracking', N'10.0.16');
END;

COMMIT;
GO
