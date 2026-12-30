CREATE SCHEMA IF NOT EXISTS "catalog";

CREATE TABLE "catalog"."Brands" (
    "Id" pg_catalog.uuid NOT NULL,
    "Name" pg_catalog.varchar(128) NOT NULL,
    "Slug" pg_catalog.varchar(160) NOT NULL,
    "Description" pg_catalog.varchar(1024),
    "LogoUrl" pg_catalog.varchar(512),
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    "UpdatedAtUtc" pg_catalog.timestamptz,
    CONSTRAINT "PK_Brands" PRIMARY KEY ("Id")
);

CREATE UNIQUE INDEX "IX_Brands_Slug" ON "catalog"."Brands" USING btree ("Slug");
