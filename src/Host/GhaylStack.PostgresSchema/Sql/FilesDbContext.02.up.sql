DROP INDEX "files"."UX_FileAsset_StorageKey" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "files"."FileAssets" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "files"."FileAssets" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "files"."FileAssets" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;

CREATE UNIQUE INDEX "UX_FileAsset_StorageKey" ON "files"."FileAssets" USING btree ("StorageKey", "TenantId") WHERE "IsDeleted" = FALSE;
