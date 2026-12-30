CREATE SCHEMA IF NOT EXISTS "files";

CREATE TABLE "files"."FileAssets" (
    "Id" pg_catalog.uuid NOT NULL,
    "OwnerType" pg_catalog.varchar(64) NOT NULL,
    "OwnerId" pg_catalog.uuid,
    "FileName" pg_catalog.varchar(260) NOT NULL,
    "OriginalFileName" pg_catalog.varchar(260) NOT NULL,
    "ContentType" pg_catalog.varchar(128) NOT NULL,
    "SizeBytes" pg_catalog.int8 NOT NULL,
    "StorageKey" pg_catalog.varchar(512) NOT NULL,
    "Visibility" pg_catalog.int4 NOT NULL,
    "Status" pg_catalog.int4 NOT NULL,
    "ScanStatus" pg_catalog.int4 NOT NULL,
    "UploadDeadline" pg_catalog.timestamptz,
    "CreatedByUserId" pg_catalog.varchar(64) NOT NULL,
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    "UpdatedAtUtc" pg_catalog.timestamptz,
    "IsDeleted" pg_catalog.bool NOT NULL,
    "DeletedOnUtc" pg_catalog.timestamptz,
    "DeletedBy" pg_catalog.varchar(64),
    CONSTRAINT "PK_FileAssets" PRIMARY KEY ("Id")
);

CREATE INDEX "IX_FileAsset_Deletion" ON "files"."FileAssets" USING btree ("IsDeleted", "DeletedOnUtc");

CREATE INDEX "IX_FileAsset_Owner" ON "files"."FileAssets" USING btree ("OwnerType", "OwnerId");

CREATE INDEX "IX_FileAsset_Status" ON "files"."FileAssets" USING btree ("Status");

CREATE UNIQUE INDEX "UX_FileAsset_StorageKey" ON "files"."FileAssets" USING btree ("StorageKey") WHERE "IsDeleted" = FALSE;
