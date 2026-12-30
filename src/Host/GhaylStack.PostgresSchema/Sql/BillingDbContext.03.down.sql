DO $gs_fence$
BEGIN
    LOCK TABLE "billing"."TopupRequests" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "billing"."TopupRequests" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "billing"."TopupRequests" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "billing"."WalletTransactions" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "billing"."WalletTransactions" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "billing"."WalletTransactions" RESTRICT;

DO $gs_fence$
BEGIN
    LOCK TABLE "billing"."Wallets" IN ACCESS EXCLUSIVE MODE;
    IF EXISTS (SELECT FROM "billing"."Wallets" WHERE TRUE) THEN
        RAISE EXCEPTION 'Existing data requires an offline reconciliation or verified restore'
            USING ERRCODE = 'P0001';
    END IF;
END;
$gs_fence$;

DROP TABLE "billing"."Wallets" RESTRICT;

DROP INDEX "billing"."ux_invoices_tenant_period_purpose" RESTRICT;

CREATE UNIQUE INDEX "ux_invoices_tenant_period_purpose" ON "billing"."Invoices" USING btree ("TenantId", "PeriodYear", "PeriodMonth", "Purpose");
