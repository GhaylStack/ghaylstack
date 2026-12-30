CREATE SCHEMA IF NOT EXISTS "workflows";

CREATE TABLE "workflows"."Definitions" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.text NOT NULL,
    "FamilyId" pg_catalog.uuid NOT NULL,
    "Version" pg_catalog.int4 NOT NULL,
    "UnitId" pg_catalog.uuid NOT NULL,
    "Name" pg_catalog.text NOT NULL,
    "PreventSelfApproval" pg_catalog.bool NOT NULL,
    "Active" pg_catalog.bool NOT NULL,
    "StepsJson" pg_catalog.jsonb NOT NULL,
    "CreatedOnUtc" pg_catalog.timestamptz NOT NULL,
    "CreatedBy" pg_catalog.text,
    "LastModifiedOnUtc" pg_catalog.timestamptz,
    "LastModifiedBy" pg_catalog.text,
    CONSTRAINT "PK_Definitions" PRIMARY KEY ("Id"),
    CONSTRAINT "AK_Definitions_TenantId_Id" UNIQUE ("TenantId", "Id")
);

CREATE TABLE "workflows"."Delegations" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.text NOT NULL,
    "UnitId" pg_catalog.uuid NOT NULL,
    "GrantorId" pg_catalog.uuid NOT NULL,
    "DelegateId" pg_catalog.uuid NOT NULL,
    "Permission" pg_catalog.text NOT NULL,
    "StartsAt" pg_catalog.timestamptz NOT NULL,
    "EndsAt" pg_catalog.timestamptz NOT NULL,
    "RevokedAt" pg_catalog.timestamptz,
    "CreatedOnUtc" pg_catalog.timestamptz NOT NULL,
    "CreatedBy" pg_catalog.text,
    "LastModifiedOnUtc" pg_catalog.timestamptz,
    "LastModifiedBy" pg_catalog.text,
    CONSTRAINT "PK_Delegations" PRIMARY KEY ("Id")
);

CREATE TABLE "workflows"."Requests" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.text NOT NULL,
    "VersionId" pg_catalog.uuid NOT NULL,
    "UnitId" pg_catalog.uuid NOT NULL,
    "RequesterId" pg_catalog.uuid NOT NULL,
    "Subject" pg_catalog.text NOT NULL,
    "SourceType" pg_catalog.text,
    "SourceId" pg_catalog.text,
    "Status" pg_catalog.text NOT NULL,
    "Step" pg_catalog.int4 NOT NULL,
    "Revision" pg_catalog.int4 NOT NULL,
    "CreatedOnUtc" pg_catalog.timestamptz NOT NULL,
    "CreatedBy" pg_catalog.text,
    "LastModifiedOnUtc" pg_catalog.timestamptz,
    "LastModifiedBy" pg_catalog.text,
    CONSTRAINT "PK_Requests" PRIMARY KEY ("Id"),
    CONSTRAINT "AK_Requests_TenantId_Id" UNIQUE ("TenantId", "Id"),
    CONSTRAINT "FK_Requests_Definitions_TenantId_VersionId" FOREIGN KEY ("TenantId", "VersionId") REFERENCES "workflows"."Definitions" ("TenantId", "Id") ON DELETE RESTRICT
);

CREATE TABLE "workflows"."Attachments" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.text NOT NULL,
    "RequestId" pg_catalog.uuid NOT NULL,
    "FileId" pg_catalog.uuid NOT NULL,
    "CreatedOnUtc" pg_catalog.timestamptz NOT NULL,
    "CreatedBy" pg_catalog.text,
    "LastModifiedOnUtc" pg_catalog.timestamptz,
    "LastModifiedBy" pg_catalog.text,
    CONSTRAINT "PK_Attachments" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_Attachments_Requests_TenantId_RequestId" FOREIGN KEY ("TenantId", "RequestId") REFERENCES "workflows"."Requests" ("TenantId", "Id") ON DELETE RESTRICT
);

CREATE TABLE "workflows"."Decisions" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.text NOT NULL,
    "RequestId" pg_catalog.uuid NOT NULL,
    "Revision" pg_catalog.int4 NOT NULL,
    "Action" pg_catalog.text NOT NULL,
    "Status" pg_catalog.text NOT NULL,
    "Step" pg_catalog.int4 NOT NULL,
    "ActorId" pg_catalog.uuid NOT NULL,
    "GrantorId" pg_catalog.uuid,
    "DelegationId" pg_catalog.uuid,
    "Comment" pg_catalog.text,
    "At" pg_catalog.timestamptz NOT NULL,
    "CreatedOnUtc" pg_catalog.timestamptz NOT NULL,
    "CreatedBy" pg_catalog.text,
    "LastModifiedOnUtc" pg_catalog.timestamptz,
    "LastModifiedBy" pg_catalog.text,
    CONSTRAINT "PK_Decisions" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_Decisions_Requests_TenantId_RequestId" FOREIGN KEY ("TenantId", "RequestId") REFERENCES "workflows"."Requests" ("TenantId", "Id") ON DELETE RESTRICT
);

CREATE UNIQUE INDEX "IX_Attachments_TenantId_FileId" ON "workflows"."Attachments" USING btree ("TenantId", "FileId");

CREATE INDEX "IX_Attachments_TenantId_RequestId" ON "workflows"."Attachments" USING btree ("TenantId", "RequestId");

CREATE UNIQUE INDEX "IX_Decisions_TenantId_RequestId_Revision" ON "workflows"."Decisions" USING btree ("TenantId", "RequestId", "Revision");

CREATE UNIQUE INDEX "IX_Definitions_TenantId_FamilyId" ON "workflows"."Definitions" USING btree ("TenantId", "FamilyId") WHERE "Active" = TRUE;

CREATE UNIQUE INDEX "IX_Definitions_TenantId_FamilyId_Version" ON "workflows"."Definitions" USING btree ("TenantId", "FamilyId", "Version");

CREATE INDEX "IX_Delegations_TenantId_DelegateId_UnitId" ON "workflows"."Delegations" USING btree ("TenantId", "DelegateId", "UnitId");

CREATE INDEX "IX_Requests_TenantId_RequesterId" ON "workflows"."Requests" USING btree ("TenantId", "RequesterId");

CREATE INDEX "IX_Requests_TenantId_Status" ON "workflows"."Requests" USING btree ("TenantId", "Status");

CREATE INDEX "IX_Requests_TenantId_VersionId" ON "workflows"."Requests" USING btree ("TenantId", "VersionId");
