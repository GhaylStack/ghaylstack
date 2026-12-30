DROP INDEX "catalog"."IX_ProductImages_ProductId" RESTRICT;

CREATE UNIQUE INDEX "IX_ProductImages_ProductId_Thumbnail" ON "catalog"."ProductImages" USING btree ("ProductId") WHERE "IsThumbnail" = TRUE;
