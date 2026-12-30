CREATE SCHEMA IF NOT EXISTS "organizations";

CREATE TABLE "organizations"."UnitTypes" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.text NOT NULL,
    "Name" pg_catalog.text NOT NULL,
    "ArabicName" pg_catalog.text,
    "CreatedOnUtc" pg_catalog.timestamptz NOT NULL,
    "CreatedBy" pg_catalog.text,
    "LastModifiedOnUtc" pg_catalog.timestamptz,
    "LastModifiedBy" pg_catalog.text,
    CONSTRAINT "PK_UnitTypes" PRIMARY KEY ("Id"),
    CONSTRAINT "AK_UnitTypes_TenantId_Id" UNIQUE ("TenantId", "Id")
);

CREATE TABLE "organizations"."Units" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.text NOT NULL,
    "ParentId" pg_catalog.uuid,
    "TypeId" pg_catalog.uuid NOT NULL,
    "Code" pg_catalog.text NOT NULL,
    "Name" pg_catalog.text NOT NULL,
    "ArabicName" pg_catalog.text,
    "Description" pg_catalog.text,
    "IsActive" pg_catalog.bool NOT NULL,
    "SortOrder" pg_catalog.int4 NOT NULL,
    "CreatedOnUtc" pg_catalog.timestamptz NOT NULL,
    "CreatedBy" pg_catalog.text,
    "LastModifiedOnUtc" pg_catalog.timestamptz,
    "LastModifiedBy" pg_catalog.text,
    CONSTRAINT "PK_Units" PRIMARY KEY ("Id"),
    CONSTRAINT "AK_Units_TenantId_Id" UNIQUE ("TenantId", "Id"),
    CONSTRAINT "FK_Units_UnitTypes_TenantId_TypeId" FOREIGN KEY ("TenantId", "TypeId") REFERENCES "organizations"."UnitTypes" ("TenantId", "Id") ON DELETE RESTRICT,
    CONSTRAINT "FK_Units_Units_TenantId_ParentId" FOREIGN KEY ("TenantId", "ParentId") REFERENCES "organizations"."Units" ("TenantId", "Id") ON DELETE RESTRICT
);

CREATE TABLE "organizations"."Grants" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.text NOT NULL,
    "OrganizationUnitId" pg_catalog.uuid NOT NULL,
    "UserId" pg_catalog.uuid NOT NULL,
    "Permission" pg_catalog.text NOT NULL,
    "IncludeDescendants" pg_catalog.bool NOT NULL,
    "ValidFromUtc" pg_catalog.timestamptz NOT NULL,
    "ValidUntilUtc" pg_catalog.timestamptz,
    "RevokedOnUtc" pg_catalog.timestamptz,
    "CreatedOnUtc" pg_catalog.timestamptz NOT NULL,
    "CreatedBy" pg_catalog.text,
    "LastModifiedOnUtc" pg_catalog.timestamptz,
    "LastModifiedBy" pg_catalog.text,
    CONSTRAINT "PK_Grants" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_Grants_Units_TenantId_OrganizationUnitId" FOREIGN KEY ("TenantId", "OrganizationUnitId") REFERENCES "organizations"."Units" ("TenantId", "Id") ON DELETE RESTRICT
);

CREATE TABLE "organizations"."History" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.text NOT NULL,
    "OrganizationUnitId" pg_catalog.uuid NOT NULL,
    "Action" pg_catalog.text NOT NULL,
    "SubjectId" pg_catalog.uuid,
    "PreviousParentId" pg_catalog.uuid,
    "NewParentId" pg_catalog.uuid,
    "CreatedOnUtc" pg_catalog.timestamptz NOT NULL,
    "CreatedBy" pg_catalog.text,
    "LastModifiedOnUtc" pg_catalog.timestamptz,
    "LastModifiedBy" pg_catalog.text,
    CONSTRAINT "PK_History" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_History_Units_TenantId_OrganizationUnitId" FOREIGN KEY ("TenantId", "OrganizationUnitId") REFERENCES "organizations"."Units" ("TenantId", "Id") ON DELETE RESTRICT
);

CREATE TABLE "organizations"."Memberships" (
    "Id" pg_catalog.uuid NOT NULL,
    "TenantId" pg_catalog.text NOT NULL,
    "OrganizationUnitId" pg_catalog.uuid NOT NULL,
    "UserId" pg_catalog.uuid NOT NULL,
    "IsPrimary" pg_catalog.bool NOT NULL,
    "ValidFromUtc" pg_catalog.timestamptz NOT NULL,
    "ValidUntilUtc" pg_catalog.timestamptz,
    "EndedOnUtc" pg_catalog.timestamptz,
    "CreatedOnUtc" pg_catalog.timestamptz NOT NULL,
    "CreatedBy" pg_catalog.text,
    "LastModifiedOnUtc" pg_catalog.timestamptz,
    "LastModifiedBy" pg_catalog.text,
    CONSTRAINT "PK_Memberships" PRIMARY KEY ("Id"),
    CONSTRAINT "FK_Memberships_Units_TenantId_OrganizationUnitId" FOREIGN KEY ("TenantId", "OrganizationUnitId") REFERENCES "organizations"."Units" ("TenantId", "Id") ON DELETE RESTRICT
);

CREATE INDEX "IX_Grants_TenantId_OrganizationUnitId" ON "organizations"."Grants" USING btree ("TenantId", "OrganizationUnitId");

CREATE INDEX "IX_Grants_TenantId_UserId_Permission" ON "organizations"."Grants" USING btree ("TenantId", "UserId", "Permission");

CREATE INDEX "IX_History_TenantId_OrganizationUnitId" ON "organizations"."History" USING btree ("TenantId", "OrganizationUnitId");

CREATE INDEX "IX_Memberships_TenantId_OrganizationUnitId" ON "organizations"."Memberships" USING btree ("TenantId", "OrganizationUnitId");

CREATE INDEX "IX_Memberships_TenantId_UserId" ON "organizations"."Memberships" USING btree ("TenantId", "UserId");

CREATE UNIQUE INDEX "IX_Units_TenantId_Code" ON "organizations"."Units" USING btree ("TenantId", "Code");

CREATE INDEX "IX_Units_TenantId_ParentId" ON "organizations"."Units" USING btree ("TenantId", "ParentId");

CREATE INDEX "IX_Units_TenantId_TypeId" ON "organizations"."Units" USING btree ("TenantId", "TypeId");

CREATE UNIQUE INDEX "IX_UnitTypes_TenantId_Name" ON "organizations"."UnitTypes" USING btree ("TenantId", "Name");
