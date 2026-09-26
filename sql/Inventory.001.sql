CREATE TABLE [Products] (
    [Id] uniqueidentifier NOT NULL,
    [Barcode] nvarchar(32) NOT NULL,
    [Name] nvarchar(120) NOT NULL,
    [Category] nvarchar(80) NOT NULL,
    [Price] decimal(18,2) NOT NULL,
    [Stock] int NOT NULL,
    [Active] bit NOT NULL,
    [Version] rowversion NOT NULL,
    CONSTRAINT [PK_Products] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_Product_Price] CHECK ([Price] > 0),
    CONSTRAINT [CK_Product_Stock] CHECK ([Stock] >= 0 AND [Stock] <= 10000000)
);
GO


CREATE TABLE [Reservations] (
    [Id] uniqueidentifier NOT NULL,
    [RequestHash] nvarchar(64) NOT NULL,
    [Released] bit NOT NULL,
    CONSTRAINT [PK_Reservations] PRIMARY KEY ([Id])
);
GO


CREATE TABLE [StockMovements] (
    [Id] uniqueidentifier NOT NULL,
    [ProductId] uniqueidentifier NOT NULL,
    [Delta] int NOT NULL,
    [Reason] nvarchar(240) NOT NULL,
    [ActorId] uniqueidentifier NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_StockMovements] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_StockMovements_Products_ProductId] FOREIGN KEY ([ProductId]) REFERENCES [Products] ([Id]) ON DELETE NO ACTION
);
GO


CREATE TABLE [ReservationLine] (
    [Id] uniqueidentifier NOT NULL,
    [ReservationId] uniqueidentifier NOT NULL,
    [ProductId] uniqueidentifier NOT NULL,
    [ProductName] nvarchar(120) NOT NULL,
    [UnitPrice] decimal(18,2) NOT NULL,
    [Quantity] int NOT NULL,
    CONSTRAINT [PK_ReservationLine] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_ReservationLine_Products_ProductId] FOREIGN KEY ([ProductId]) REFERENCES [Products] ([Id]) ON DELETE NO ACTION,
    CONSTRAINT [FK_ReservationLine_Reservations_ReservationId] FOREIGN KEY ([ReservationId]) REFERENCES [Reservations] ([Id]) ON DELETE CASCADE
);
GO


CREATE UNIQUE INDEX [IX_Products_Barcode] ON [Products] ([Barcode]);
GO


CREATE INDEX [IX_ReservationLine_ProductId] ON [ReservationLine] ([ProductId]);
GO


CREATE INDEX [IX_ReservationLine_ReservationId] ON [ReservationLine] ([ReservationId]);
GO


CREATE INDEX [IX_StockMovements_ProductId_CreatedAt] ON [StockMovements] ([ProductId], [CreatedAt]);
GO


