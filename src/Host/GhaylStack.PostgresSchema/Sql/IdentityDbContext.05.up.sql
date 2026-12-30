CREATE TABLE "identity"."ImpersonationGrants" (
    "Id" pg_catalog.uuid NOT NULL,
    "Jti" pg_catalog.varchar(64) NOT NULL,
    "ActorUserId" pg_catalog.varchar(64) NOT NULL,
    "ActorUserName" pg_catalog.varchar(256),
    "ActorTenantId" pg_catalog.varchar(64) NOT NULL,
    "ImpersonatedUserId" pg_catalog.varchar(64) NOT NULL,
    "ImpersonatedUserName" pg_catalog.varchar(256),
    "ImpersonatedTenantId" pg_catalog.varchar(64) NOT NULL,
    "Reason" pg_catalog.varchar(500) NOT NULL,
    "StartedAtUtc" pg_catalog.timestamptz NOT NULL,
    "ExpiresAtUtc" pg_catalog.timestamptz NOT NULL,
    "EndedAtUtc" pg_catalog.timestamptz,
    "RevokedAtUtc" pg_catalog.timestamptz,
    "RevokedByUserId" pg_catalog.varchar(64),
    "RevokedByUserName" pg_catalog.varchar(256),
    "RevokeReason" pg_catalog.varchar(500),
    "ClientId" pg_catalog.varchar(128),
    "IpAddress" pg_catalog.varchar(64),
    "UserAgent" pg_catalog.varchar(512),
    CONSTRAINT "PK_ImpersonationGrants" PRIMARY KEY ("Id")
);

CREATE INDEX "IX_ImpersonationGrants_ActorUserId_StartedAtUtc" ON "identity"."ImpersonationGrants" USING btree ("ActorUserId", "StartedAtUtc");

CREATE INDEX "IX_ImpersonationGrants_ImpersonatedTenantId_StartedAtUtc" ON "identity"."ImpersonationGrants" USING btree ("ImpersonatedTenantId", "StartedAtUtc");

CREATE UNIQUE INDEX "IX_ImpersonationGrants_Jti" ON "identity"."ImpersonationGrants" USING btree ("Jti");
