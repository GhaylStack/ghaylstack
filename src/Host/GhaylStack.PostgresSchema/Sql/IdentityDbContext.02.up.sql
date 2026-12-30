CREATE TABLE "identity"."UserSessions" (
    "Id" pg_catalog.uuid NOT NULL,
    "UserId" pg_catalog.varchar(450) NOT NULL,
    "RefreshTokenHash" pg_catalog.varchar(256) NOT NULL,
    "IpAddress" pg_catalog.varchar(45) NOT NULL,
    "UserAgent" pg_catalog.varchar(1024) NOT NULL,
    "DeviceType" pg_catalog.varchar(50),
    "Browser" pg_catalog.varchar(100),
    "BrowserVersion" pg_catalog.varchar(50),
    "OperatingSystem" pg_catalog.varchar(100),
    "OsVersion" pg_catalog.varchar(50),
    "CreatedAt" pg_catalog.timestamptz DEFAULT CURRENT_TIMESTAMP NOT NULL,
    "LastActivityAt" pg_catalog.timestamptz NOT NULL,
    "ExpiresAt" pg_catalog.timestamptz NOT NULL,
    "IsRevoked" pg_catalog.bool NOT NULL,
    "RevokedAt" pg_catalog.timestamptz,
    "RevokedBy" pg_catalog.varchar(450),
    "RevokedReason" pg_catalog.varchar(500),
    CONSTRAINT "PK_UserSessions" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_UserSessions_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "identity"."Users" ("Id") ON DELETE CASCADE
);

CREATE INDEX "IX_UserSessions_RefreshTokenHash" ON "identity"."UserSessions" USING btree ("RefreshTokenHash");

CREATE INDEX "IX_UserSessions_UserId" ON "identity"."UserSessions" USING btree ("UserId");

CREATE INDEX "IX_UserSessions_UserId_IsRevoked" ON "identity"."UserSessions" USING btree ("UserId", "IsRevoked");
