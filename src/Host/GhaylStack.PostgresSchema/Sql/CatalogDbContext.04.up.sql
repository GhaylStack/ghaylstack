DROP INDEX "catalog"."IX_Products_Sku" RESTRICT;

DROP INDEX "catalog"."IX_Products_Slug" RESTRICT;

DROP INDEX "catalog"."IX_Categories_Slug" RESTRICT;

DROP INDEX "catalog"."IX_Brands_Slug" RESTRICT;

ALTER TABLE "catalog"."Products" ADD COLUMN "DeletedBy" pg_catalog.varchar(64);

ALTER TABLE "catalog"."Products" ADD COLUMN "DeletedOnUtc" pg_catalog.timestamptz;

ALTER TABLE "catalog"."Products" ADD COLUMN "IsDeleted" pg_catalog.bool DEFAULT FALSE NOT NULL;

ALTER TABLE "catalog"."Categories" ADD COLUMN "DeletedBy" pg_catalog.varchar(64);

ALTER TABLE "catalog"."Categories" ADD COLUMN "DeletedOnUtc" pg_catalog.timestamptz;

ALTER TABLE "catalog"."Categories" ADD COLUMN "IsDeleted" pg_catalog.bool DEFAULT FALSE NOT NULL;

ALTER TABLE "catalog"."Brands" ADD COLUMN "DeletedBy" pg_catalog.varchar(64);

ALTER TABLE "catalog"."Brands" ADD COLUMN "DeletedOnUtc" pg_catalog.timestamptz;

ALTER TABLE "catalog"."Brands" ADD COLUMN "IsDeleted" pg_catalog.bool DEFAULT FALSE NOT NULL;

CREATE INDEX "IX_Products_IsDeleted" ON "catalog"."Products" USING btree ("IsDeleted");

CREATE UNIQUE INDEX "IX_Products_Sku" ON "catalog"."Products" USING btree ("Sku") WHERE "IsDeleted" = FALSE;

CREATE UNIQUE INDEX "IX_Products_Slug" ON "catalog"."Products" USING btree ("Slug") WHERE "IsDeleted" = FALSE;

CREATE INDEX "IX_Categories_IsDeleted" ON "catalog"."Categories" USING btree ("IsDeleted");

CREATE UNIQUE INDEX "IX_Categories_Slug" ON "catalog"."Categories" USING btree ("Slug") WHERE "IsDeleted" = FALSE;

CREATE INDEX "IX_Brands_IsDeleted" ON "catalog"."Brands" USING btree ("IsDeleted");

CREATE UNIQUE INDEX "IX_Brands_Slug" ON "catalog"."Brands" USING btree ("Slug") WHERE "IsDeleted" = FALSE;
