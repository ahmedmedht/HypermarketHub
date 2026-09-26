CREATE TABLE [Accounts] (
    [Id] uniqueidentifier NOT NULL,
    [Email] nvarchar(254) NOT NULL,
    [DisplayName] nvarchar(100) NOT NULL,
    [PasswordHash] nvarchar(512) NOT NULL,
    [Role] nvarchar(16) NOT NULL,
    [Active] bit NOT NULL,
    [FailedAttempts] int NOT NULL,
    [LockedUntil] datetimeoffset NULL,
    [Version] rowversion NOT NULL,
    CONSTRAINT [PK_Accounts] PRIMARY KEY ([Id]),
    CONSTRAINT [CK_Account_Role] CHECK ([Role] IN ('Owner','Staff','Customer'))
);
GO


CREATE TABLE [SecurityEvents] (
    [Id] uniqueidentifier NOT NULL,
    [AccountId] uniqueidentifier NOT NULL,
    [Action] nvarchar(80) NOT NULL,
    [CreatedAt] datetimeoffset NOT NULL,
    CONSTRAINT [PK_SecurityEvents] PRIMARY KEY ([Id])
);
GO


CREATE TABLE [RefreshSessions] (
    [Id] uniqueidentifier NOT NULL,
    [AccountId] uniqueidentifier NOT NULL,
    [FamilyId] uniqueidentifier NOT NULL,
    [TokenHash] nvarchar(64) NOT NULL,
    [ExpiresAt] datetimeoffset NOT NULL,
    [RevokedAt] datetimeoffset NULL,
    CONSTRAINT [PK_RefreshSessions] PRIMARY KEY ([Id]),
    CONSTRAINT [FK_RefreshSessions_Accounts_AccountId] FOREIGN KEY ([AccountId]) REFERENCES [Accounts] ([Id]) ON DELETE NO ACTION
);
GO


CREATE UNIQUE INDEX [IX_Accounts_Email] ON [Accounts] ([Email]);
GO


CREATE INDEX [IX_RefreshSessions_AccountId] ON [RefreshSessions] ([AccountId]);
GO


CREATE INDEX [IX_RefreshSessions_FamilyId] ON [RefreshSessions] ([FamilyId]);
GO


CREATE UNIQUE INDEX [IX_RefreshSessions_TokenHash] ON [RefreshSessions] ([TokenHash]);
GO


CREATE INDEX [IX_SecurityEvents_AccountId_CreatedAt] ON [SecurityEvents] ([AccountId], [CreatedAt]);
GO


