CREATE INDEX "IX_FileAsset_LegacyKey" ON "files"."FileAssets" USING btree ("Id") WHERE "StorageKey" NOT LIKE 'public/%' AND "StorageKey" NOT LIKE 'private/%' AND "Visibility" = 0 AND "Status" = 1;
