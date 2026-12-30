CREATE UNIQUE INDEX "ux_wallet_transactions_topup_reference" ON "billing"."WalletTransactions" USING btree ("ReferenceId") WHERE "Kind" = 0;
