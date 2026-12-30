DROP INDEX "catalog"."IX_Products_Sku" RESTRICT;

DROP INDEX "catalog"."IX_Products_Slug" RESTRICT;

DROP INDEX "catalog"."IX_Categories_Slug" RESTRICT;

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

ALTER TABLE "catalog"."Products" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;

DO $gs_fence$
BEGIN
    LOCK TABLE "catalog"."ProductImages" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "catalog"."ProductImages" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "catalog"."ProductImages" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;

DO $gs_fence$
BEGIN
    LOCK TABLE "catalog"."Categories" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "catalog"."Categories" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "catalog"."Categories" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;

DO $gs_fence$
BEGIN
    LOCK TABLE "catalog"."Brands" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "catalog"."Brands" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "catalog"."Brands" ADD COLUMN "TenantId" pg_catalog.text DEFAULT ''::pg_catalog.text NOT NULL;

CREATE UNIQUE INDEX "IX_Products_Sku" ON "catalog"."Products" USING btree ("Sku", "TenantId") WHERE "IsDeleted" = FALSE;

CREATE UNIQUE INDEX "IX_Products_Slug" ON "catalog"."Products" USING btree ("Slug", "TenantId") WHERE "IsDeleted" = FALSE;

CREATE UNIQUE INDEX "IX_Categories_Slug" ON "catalog"."Categories" USING btree ("Slug", "TenantId") WHERE "IsDeleted" = FALSE;

CREATE UNIQUE INDEX "IX_Brands_Slug" ON "catalog"."Brands" USING btree ("Slug", "TenantId") WHERE "IsDeleted" = FALSE;
