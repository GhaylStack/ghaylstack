DROP INDEX "catalog"."IX_Products_IsDeleted" RESTRICT;

DROP INDEX "catalog"."IX_Products_Sku" RESTRICT;

DROP INDEX "catalog"."IX_Products_Slug" RESTRICT;

DROP INDEX "catalog"."IX_Categories_IsDeleted" RESTRICT;

DROP INDEX "catalog"."IX_Categories_Slug" RESTRICT;

DROP INDEX "catalog"."IX_Brands_IsDeleted" RESTRICT;

DROP INDEX "catalog"."IX_Brands_Slug" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "catalog"."Products" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "catalog"."Products" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "catalog"."Products" DROP COLUMN "DeletedBy" RESTRICT;

ALTER TABLE "catalog"."Products" DROP COLUMN "DeletedOnUtc" RESTRICT;

ALTER TABLE "catalog"."Products" DROP COLUMN "IsDeleted" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "catalog"."Categories" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "catalog"."Categories" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "catalog"."Categories" DROP COLUMN "DeletedBy" RESTRICT;

ALTER TABLE "catalog"."Categories" DROP COLUMN "DeletedOnUtc" RESTRICT;

ALTER TABLE "catalog"."Categories" DROP COLUMN "IsDeleted" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "catalog"."Brands" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "catalog"."Brands" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "catalog"."Brands" DROP COLUMN "DeletedBy" RESTRICT;

ALTER TABLE "catalog"."Brands" DROP COLUMN "DeletedOnUtc" RESTRICT;

ALTER TABLE "catalog"."Brands" DROP COLUMN "IsDeleted" RESTRICT;

CREATE UNIQUE INDEX "IX_Products_Sku" ON "catalog"."Products" USING btree ("Sku");

CREATE UNIQUE INDEX "IX_Products_Slug" ON "catalog"."Products" USING btree ("Slug");

CREATE UNIQUE INDEX "IX_Categories_Slug" ON "catalog"."Categories" USING btree ("Slug");

CREATE UNIQUE INDEX "IX_Brands_Slug" ON "catalog"."Brands" USING btree ("Slug");
