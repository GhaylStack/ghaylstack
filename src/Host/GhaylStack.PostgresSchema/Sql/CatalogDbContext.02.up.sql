CREATE TABLE "catalog"."Categories" (
    "Id" pg_catalog.uuid NOT NULL,
    "Name" pg_catalog.varchar(128) NOT NULL,
    "Slug" pg_catalog.varchar(160) NOT NULL,
    "Description" pg_catalog.varchar(1024),
    "ParentCategoryId" pg_catalog.uuid,
    "CreatedAtUtc" pg_catalog.timestamptz NOT NULL,
    "UpdatedAtUtc" pg_catalog.timestamptz,
    CONSTRAINT "PK_Categories" PRIMARY KEY ("Id")
);

CREATE INDEX "IX_Categories_ParentCategoryId" ON "catalog"."Categories" USING btree ("ParentCategoryId");

CREATE UNIQUE INDEX "IX_Categories_Slug" ON "catalog"."Categories" USING btree ("Slug");
