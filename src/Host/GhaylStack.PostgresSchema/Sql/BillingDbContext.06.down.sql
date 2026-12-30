DO $gs_fence$
BEGIN
    LOCK TABLE "billing"."WalletTransactions" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "billing"."WalletTransactions" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "billing"."WalletTransactions" DROP COLUMN "Currency" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "billing"."Plans" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "billing"."Plans" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "billing"."Plans" DROP COLUMN "AnnualPriceCurrency" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "billing"."InvoiceLineItems" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "billing"."InvoiceLineItems" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

ALTER TABLE "billing"."InvoiceLineItems" DROP COLUMN "AmountCurrency" RESTRICT;
