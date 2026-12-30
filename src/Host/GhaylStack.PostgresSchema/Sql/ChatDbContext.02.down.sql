DO $gs_fence$
BEGIN
    LOCK TABLE "chat"."MessageMentions" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "chat"."MessageMentions" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "chat"."MessageMentions" RESTRICT;
