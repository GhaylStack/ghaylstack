DROP INDEX "catalog"."IX_ProductImages_ProductId_Thumbnail" RESTRICT;

CREATE INDEX "IX_ProductImages_ProductId" ON "catalog"."ProductImages" USING btree ("ProductId");
