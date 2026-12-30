CREATE TABLE "catalog"."Products" (
    "Id" pg_catalog.uuid NOT NULL,
    "Sku" pg_catalog.varchar(64) NOT NULL,
    "Name" pg_catalog.varchar(200) NOT NULL,
    "Slug" pg_catalog.varchar(220) NOT NULL,
    "Description" pg_catalog.varchar(4000),
    "BrandId" pg_catalog.uuid NOT NULL,
    "CategoryId" pg_catalog.uuid NOT NULL,
    "PriceAmount" pg_catalog.numeric(18,4) NOT NULL,
    "PriceCurrency" pg_catalog.varchar(3) NOT NULL,
    "Stock" pg_catalog.int4 NOT NULL,
    "IsActive" pg_catalog.bool NOT NULL,
    "ImageUrl" pg_catalog.varchar(512),
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    "UpdatedAtUtc" pg_catalog.timestamptz,
    CONSTRAINT "PK_Products" PRIMARY KEY ("Id")
);

CREATE INDEX "IX_Products_BrandId" ON "catalog"."Products" USING btree ("BrandId");

CREATE INDEX "IX_Products_CategoryId" ON "catalog"."Products" USING btree ("CategoryId");

CREATE UNIQUE INDEX "IX_Products_Sku" ON "catalog"."Products" USING btree ("Sku");

CREATE UNIQUE INDEX "IX_Products_Slug" ON "catalog"."Products" USING btree ("Slug");
