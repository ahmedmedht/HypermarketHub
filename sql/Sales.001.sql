CREATE TABLE [Orders] (
    [Id] uniqueidentifier NOT NULL,
    [CustomerId] uniqueidentifier NOT NULL,
    [IdempotencyKey] uniqueidentifier NOT NULL,
    [RequestHash] nvarchar(64) NOT NULL,
    [MaximumTotal] decimal(18,2) NOT NULL,
    [Total] decimal(18,2) NOT NULL,
    [Currency] nvarchar(3) NOT NULL,
    [Status] nvarchar(24) NOT NULL,
    [FailureReason] nvarchar(240) NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    [NextAttemptAt] datetimeoffset NOT NULL,
    [Attempts] int NOT NULL,
    [Version] rowversion NOT NULL,
    CONSTRAINT [PK_Orders] PRIMARY KEY ([Id])
);
GO


CREATE TABLE [OrderEvent] (
    [Id] uniqueidentifier NOT NULL,
    [OrderId] uniqueidentifier NOT NULL,
    [Action] nvarchar(80) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_OrderEvent] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_OrderEvent_Orders_OrderId] FOREIGN KEY ([OrderId]) REFERENCES [Orders] ([Id]) ON DELETE CASCADE
);
GO


CREATE TABLE [OrderLine] (
    [Id] uniqueidentifier NOT NULL,
    [OrderId] uniqueidentifier NOT NULL,
    [ProductId] uniqueidentifier NOT NULL,
    [ProductName] nvarchar(120) NOT NULL,
    [UnitPrice] decimal(18,2) NOT NULL,
    [Quantity] int NOT NULL,
    CONSTRAINT [PK_OrderLine] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_OrderLine_Orders_OrderId] FOREIGN KEY ([OrderId]) REFERENCES [Orders] ([Id]) ON DELETE CASCADE
);
GO


CREATE INDEX [IX_OrderEvent_OrderId] ON [OrderEvent] ([OrderId]);
GO


CREATE UNIQUE INDEX [IX_OrderLine_OrderId_ProductId] ON [OrderLine] ([OrderId], [ProductId]);
GO


CREATE UNIQUE INDEX [IX_Orders_CustomerId_IdempotencyKey] ON [Orders] ([CustomerId], [IdempotencyKey]);
GO


CREATE INDEX [IX_Orders_Status_NextAttemptAt] ON [Orders] ([Status], [NextAttemptAt]);
GO


