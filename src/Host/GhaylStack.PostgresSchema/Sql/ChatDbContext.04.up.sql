ALTER TABLE "chat"."Messages" ADD COLUMN "BodyTsv" pg_catalog.tsvector GENERATED ALWAYS AS (pg_catalog.to_tsvector('pg_catalog.english'::pg_catalog.regconfig, COALESCE("Body", ''::pg_catalog.text))) STORED;

CREATE INDEX "IX_Messages_BodyTsv" ON "chat"."Messages" USING gin ("BodyTsv" pg_catalog."tsvector_ops");
