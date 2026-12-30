DO $gs_shape$
BEGIN
  IF EXISTS (
    WITH managed AS (
      SELECT c.oid, c.relname, c.relkind, c.relpersistence, c.relispartition,
             c.relnamespace, c.relowner, c.relrowsecurity, c.relforcerowsecurity, c.relhasrules
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = 'billing' AND c.relname = ANY(ARRAY['InvoiceLineItems','Invoices','Plans','Subscriptions','TopupRequests','UsageSnapshots','WalletTransactions','Wallets']::pg_catalog.name[])
    ), expected(fact) AS (
      SELECT pg_catalog.jsonb_array_elements($gs_expected$[["t","InvoiceLineItems",true],["c","InvoiceLineItems",1,"Id","uuid",false,"","",null,true],["c","InvoiceLineItems",2,"InvoiceId","uuid",false,"","",null,true],["c","InvoiceLineItems",3,"Kind","integer",false,"","",null,true],["c","InvoiceLineItems",4,"Resource","integer",true,"","",null,true],["c","InvoiceLineItems",5,"Description","character varying(512)",false,"","",null,true],["c","InvoiceLineItems",6,"Quantity","numeric(18,4)",false,"","",null,true],["c","InvoiceLineItems",7,"UnitPrice","numeric(18,4)",false,"","",null,true],["c","InvoiceLineItems",8,"Amount","numeric(18,4)",false,"","",null,true],["c","InvoiceLineItems",9,"AmountCurrency","character varying(8)",false,"","",null,true],["k","InvoiceLineItems","PK_InvoiceLineItems","p",["Id"],null,true],["i","InvoiceLineItems","PK_InvoiceLineItems","btree",true,true,[["Id",0,"default"]],null,true],["k","InvoiceLineItems","FK_InvoiceLineItems_Invoices_InvoiceId","f",["InvoiceId"],["billing","Invoices",["Id"],"c"],true],["i","InvoiceLineItems","IX_InvoiceLineItems_InvoiceId","btree",false,false,[["InvoiceId",0,"default"]],null,true],["t","Invoices",true],["c","Invoices",1,"Id","uuid",false,"","",null,true],["c","Invoices",2,"TenantId","character varying(64)",false,"","",null,true],["c","Invoices",3,"InvoiceNumber","character varying(64)",false,"","",null,true],["c","Invoices",4,"PeriodYear","integer",false,"","",null,true],["c","Invoices",5,"PeriodMonth","integer",false,"","",null,true],["c","Invoices",6,"Currency","character varying(8)",false,"","",null,true],["c","Invoices",7,"SubtotalAmount","numeric(18,4)",false,"","",null,true],["c","Invoices",8,"Status","integer",false,"","",null,true],["c","Invoices",9,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Invoices",10,"IssuedAtUtc","timestamp with time zone",true,"","",null,true],["c","Invoices",11,"DueAtUtc","timestamp with time zone",true,"","",null,true],["c","Invoices",12,"PaidAtUtc","timestamp with time zone",true,"","",null,true],["c","Invoices",13,"VoidedAtUtc","timestamp with time zone",true,"","",null,true],["c","Invoices",14,"Notes","character varying(2048)",true,"","",null,true],["c","Invoices",15,"PeriodEndUtc","timestamp with time zone",true,"","",null,true],["c","Invoices",16,"PeriodStartUtc","timestamp with time zone",true,"","",null,true],["c","Invoices",17,"Purpose","integer",false,"","","0",true],["k","Invoices","PK_Invoices","p",["Id"],null,true],["i","Invoices","PK_Invoices","btree",true,true,[["Id",0,"default"]],null,true],["i","Invoices","IX_Invoices_InvoiceNumber","btree",true,false,[["InvoiceNumber",0,"default"]],null,true],["i","Invoices","IX_Invoices_Status","btree",false,false,[["Status",0,"default"]],null,true],["i","Invoices","ux_invoices_tenant_period_purpose","btree",true,false,[["TenantId",0,"default"],["PeriodYear",0,"default"],["PeriodMonth",0,"default"],["Purpose",0,"default"]],"(\"Purpose\" <> 2)",true],["t","Plans",true],["c","Plans",1,"Id","uuid",false,"","",null,true],["c","Plans",2,"Key","character varying(64)",false,"","",null,true],["c","Plans",3,"Name","character varying(128)",false,"","",null,true],["c","Plans",4,"Currency","character varying(8)",false,"","",null,true],["c","Plans",5,"MonthlyBasePrice","numeric(18,4)",false,"","",null,true],["c","Plans",6,"IsActive","boolean",false,"","",null,true],["c","Plans",7,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Plans",8,"UpdatedAtUtc","timestamp with time zone",true,"","",null,true],["c","Plans",9,"OverageRates","jsonb",false,"","","'{}'::jsonb",true],["c","Plans",10,"AnnualPrice","numeric(18,4)",true,"","",null,true],["c","Plans",11,"Interval","integer",false,"","","0",true],["c","Plans",12,"AnnualPriceCurrency","character varying(8)",true,"","",null,true],["k","Plans","PK_Plans","p",["Id"],null,true],["i","Plans","PK_Plans","btree",true,true,[["Id",0,"default"]],null,true],["i","Plans","IX_Plans_Key","btree",true,false,[["Key",0,"default"]],null,true],["t","Subscriptions",true],["c","Subscriptions",1,"Id","uuid",false,"","",null,true],["c","Subscriptions",2,"TenantId","character varying(64)",false,"","",null,true],["c","Subscriptions",3,"PlanId","uuid",false,"","",null,true],["c","Subscriptions",4,"StartUtc","timestamp with time zone",false,"","",null,true],["c","Subscriptions",5,"EndUtc","timestamp with time zone",true,"","",null,true],["c","Subscriptions",6,"Status","integer",false,"","",null,true],["c","Subscriptions",7,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Subscriptions",8,"UpdatedAtUtc","timestamp with time zone",true,"","",null,true],["k","Subscriptions","PK_Subscriptions","p",["Id"],null,true],["i","Subscriptions","PK_Subscriptions","btree",true,true,[["Id",0,"default"]],null,true],["i","Subscriptions","IX_Subscriptions_TenantId_Status","btree",false,false,[["TenantId",0,"default"],["Status",0,"default"]],null,true],["i","Subscriptions","ux_subscriptions_tenantid_active","btree",true,false,[["TenantId",0,"default"]],"(\"Status\" = 0)",true],["t","TopupRequests",true],["c","TopupRequests",1,"Id","uuid",false,"","",null,true],["c","TopupRequests",2,"TenantId","character varying(64)",false,"","",null,true],["c","TopupRequests",3,"Amount","numeric(18,4)",false,"","",null,true],["c","TopupRequests",4,"Currency","character varying(8)",false,"","",null,true],["c","TopupRequests",5,"Note","character varying(512)",true,"","",null,true],["c","TopupRequests",6,"Status","integer",false,"","",null,true],["c","TopupRequests",7,"InvoiceId","uuid",true,"","",null,true],["c","TopupRequests",8,"RequestedBy","character varying(64)",true,"","",null,true],["c","TopupRequests",9,"DecisionNote","character varying(512)",true,"","",null,true],["c","TopupRequests",10,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","TopupRequests",11,"DecidedAtUtc","timestamp with time zone",true,"","",null,true],["c","TopupRequests",12,"CompletedAtUtc","timestamp with time zone",true,"","",null,true],["k","TopupRequests","PK_TopupRequests","p",["Id"],null,true],["i","TopupRequests","PK_TopupRequests","btree",true,true,[["Id",0,"default"]],null,true],["i","TopupRequests","IX_TopupRequests_InvoiceId","btree",false,false,[["InvoiceId",0,"default"]],null,true],["i","TopupRequests","IX_TopupRequests_TenantId_Status","btree",false,false,[["TenantId",0,"default"],["Status",0,"default"]],null,true],["t","UsageSnapshots",true],["c","UsageSnapshots",1,"Id","uuid",false,"","",null,true],["c","UsageSnapshots",2,"TenantId","character varying(64)",false,"","",null,true],["c","UsageSnapshots",3,"PeriodYear","integer",false,"","",null,true],["c","UsageSnapshots",4,"PeriodMonth","integer",false,"","",null,true],["c","UsageSnapshots",5,"Resource","integer",false,"","",null,true],["c","UsageSnapshots",6,"UsedUnits","bigint",false,"","",null,true],["c","UsageSnapshots",7,"LimitUnits","bigint",false,"","",null,true],["c","UsageSnapshots",8,"CapturedAtUtc","timestamp with time zone",false,"","",null,true],["k","UsageSnapshots","PK_UsageSnapshots","p",["Id"],null,true],["i","UsageSnapshots","PK_UsageSnapshots","btree",true,true,[["Id",0,"default"]],null,true],["i","UsageSnapshots","ux_usage_snapshots_tenant_period_resource","btree",true,false,[["TenantId",0,"default"],["PeriodYear",0,"default"],["PeriodMonth",0,"default"],["Resource",0,"default"]],null,true],["t","WalletTransactions",true],["c","WalletTransactions",1,"Id","uuid",false,"","",null,true],["c","WalletTransactions",2,"WalletId","uuid",false,"","",null,true],["c","WalletTransactions",3,"TenantId","character varying(64)",false,"","",null,true],["c","WalletTransactions",4,"Amount","numeric(18,4)",false,"","",null,true],["c","WalletTransactions",5,"Kind","integer",false,"","",null,true],["c","WalletTransactions",6,"Description","character varying(256)",false,"","",null,true],["c","WalletTransactions",7,"ReferenceId","character varying(128)",true,"","",null,true],["c","WalletTransactions",8,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","WalletTransactions",9,"Currency","character varying(8)",false,"","",null,true],["k","WalletTransactions","PK_WalletTransactions","p",["Id"],null,true],["i","WalletTransactions","PK_WalletTransactions","btree",true,true,[["Id",0,"default"]],null,true],["k","WalletTransactions","FK_WalletTransactions_Wallets_WalletId","f",["WalletId"],["billing","Wallets",["Id"],"c"],true],["i","WalletTransactions","IX_WalletTransactions_TenantId","btree",false,false,[["TenantId",0,"default"]],null,true],["i","WalletTransactions","IX_WalletTransactions_WalletId_CreatedAtUtc","btree",false,false,[["WalletId",0,"default"],["CreatedAtUtc",0,"default"]],null,true],["i","WalletTransactions","ux_wallet_transactions_topup_reference","btree",true,false,[["ReferenceId",0,"default"]],"(\"Kind\" = 0)",true],["t","Wallets",true],["c","Wallets",1,"Id","uuid",false,"","",null,true],["c","Wallets",2,"TenantId","character varying(64)",false,"","",null,true],["c","Wallets",3,"Currency","character varying(8)",false,"","",null,true],["c","Wallets",4,"Balance","numeric(18,4)",false,"","",null,true],["c","Wallets",5,"Status","integer",false,"","",null,true],["c","Wallets",6,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Wallets",7,"UpdatedAtUtc","timestamp with time zone",true,"","",null,true],["k","Wallets","PK_Wallets","p",["Id"],null,true],["i","Wallets","PK_Wallets","btree",true,true,[["Id",0,"default"]],null,true],["i","Wallets","ux_wallets_tenantid","btree",true,false,[["TenantId",0,"default"]],null,true]]$gs_expected$::pg_catalog.jsonb)
    ), actual(fact) AS (
    SELECT pg_catalog.jsonb_build_array('t', m.relname,
      m.relkind = 'r' AND m.relpersistence = 'p' AND NOT m.relispartition AND
      NOT m.relrowsecurity AND NOT m.relforcerowsecurity AND NOT m.relhasrules AND
      NOT EXISTS (SELECT FROM pg_catalog.pg_trigger t
                  WHERE t.tgrelid = m.oid AND NOT t.tgisinternal) AND
      NOT EXISTS (SELECT FROM pg_catalog.pg_inherits h
                  WHERE h.inhrelid = m.oid OR h.inhparent = m.oid))
    FROM managed m
    UNION ALL
    SELECT pg_catalog.jsonb_build_array('c', m.relname,
      pg_catalog.row_number() OVER (PARTITION BY m.oid ORDER BY a.attnum),
      a.attname, pg_catalog.format_type(a.atttypid, a.atttypmod), NOT a.attnotnull,
      a.attidentity::pg_catalog.text, a.attgenerated::pg_catalog.text,
      pg_catalog.pg_get_expr(d.adbin, d.adrelid),
      t.typnamespace = 'pg_catalog'::pg_catalog.regnamespace AND a.attcollation = t.typcollation
      AND (a.attidentity = '' OR 1 = (
        SELECT pg_catalog.count(*) FROM pg_catalog.pg_depend b
        JOIN pg_catalog.pg_class s ON s.oid = b.objid
        JOIN pg_catalog.pg_sequence q ON q.seqrelid = s.oid
        WHERE b.refobjid = m.oid AND b.refobjsubid = a.attnum AND b.deptype = 'i'
          AND b.classid = 'pg_catalog.pg_class'::pg_catalog.regclass AND b.refclassid = b.classid
          AND s.relkind = 'S' AND s.relnamespace = m.relnamespace AND s.relowner = m.relowner
          AND q.seqtypid = a.atttypid)))
    FROM managed m
    JOIN pg_catalog.pg_attribute a ON a.attrelid = m.oid
    JOIN pg_catalog.pg_type t ON t.oid = a.atttypid
    LEFT JOIN pg_catalog.pg_attrdef d ON d.adrelid = m.oid AND d.adnum = a.attnum
    WHERE a.attnum > 0 AND NOT a.attisdropped
    UNION ALL
    SELECT pg_catalog.jsonb_build_array('k', m.relname, k.conname, k.contype::pg_catalog.text,
      ARRAY(SELECT a.attname FROM pg_catalog.unnest(k.conkey) WITH ORDINALITY AS v(num, pos)
            JOIN pg_catalog.pg_attribute a ON a.attrelid = m.oid AND a.attnum = v.num ORDER BY v.pos),
      CASE WHEN k.contype = 'f' THEN pg_catalog.jsonb_build_array(n.nspname, r.relname,
        ARRAY(SELECT a.attname FROM pg_catalog.unnest(k.confkey) WITH ORDINALITY AS v(num, pos)
              JOIN pg_catalog.pg_attribute a ON a.attrelid = r.oid AND a.attnum = v.num ORDER BY v.pos),
        k.confdeltype::pg_catalog.text) END,
      k.convalidated AND k.conenforced AND NOT k.condeferrable AND NOT k.condeferred AND
      CASE WHEN k.contype = 'f' THEN k.confupdtype = 'a' AND k.confmatchtype = 's'
           ELSE support.relname = k.conname END)
    FROM managed m
    JOIN pg_catalog.pg_constraint k ON k.conrelid = m.oid
    LEFT JOIN pg_catalog.pg_class support ON support.oid = k.conindid
    LEFT JOIN pg_catalog.pg_class r ON r.oid = k.confrelid
    LEFT JOIN pg_catalog.pg_namespace n ON n.oid = r.relnamespace
    WHERE k.contype <> 'n' OR NOT k.conenforced OR NOT k.convalidated
    UNION ALL
    SELECT pg_catalog.jsonb_build_array('i', m.relname, x.relname, am.amname,
      i.indisunique, i.indisprimary,
      ARRAY(SELECT pg_catalog.jsonb_build_array(a.attname, i.indoption[p],
              CASE WHEN i.indcollation[p] <> a.attcollation THEN NULL
                   WHEN oc.opcnamespace = 'pg_catalog'::pg_catalog.regnamespace AND am.amname = 'btree'
                        AND oc.opcdefault THEN 'default'::pg_catalog.text
                   WHEN oc.opcnamespace = 'pg_catalog'::pg_catalog.regnamespace AND oc.opcname <> 'gin_trgm_ops'
                        THEN oc.opcname::pg_catalog.text
                   WHEN oc.opcname = 'gin_trgm_ops' AND EXISTS (
                     SELECT FROM pg_catalog.pg_depend d
                     JOIN pg_catalog.pg_extension e ON e.oid = d.refobjid
                     WHERE d.classid = 'pg_catalog.pg_opclass'::pg_catalog.regclass AND d.objid = oc.oid
                       AND d.refclassid = 'pg_catalog.pg_extension'::pg_catalog.regclass
                       AND d.deptype = 'e' AND e.extname = 'pg_trgm' AND e.extnamespace = oc.opcnamespace)
                        THEN oc.opcname::pg_catalog.text END)
            FROM pg_catalog.generate_series(0, i.indnkeyatts - 1) AS g(p)
            JOIN pg_catalog.pg_attribute a ON a.attrelid = m.oid AND a.attnum = i.indkey[p]
            JOIN pg_catalog.pg_opclass oc ON oc.oid = i.indclass[p] ORDER BY p),
      pg_catalog.pg_get_expr(i.indpred, i.indrelid),
      i.indisvalid AND i.indisready AND i.indislive AND i.indimmediate AND NOT i.indisexclusion
      AND NOT i.indnullsnotdistinct AND i.indnatts = i.indnkeyatts AND i.indexprs IS NULL
      AND x.relkind = 'i' AND x.relnamespace = m.relnamespace)
    FROM managed m
    JOIN pg_catalog.pg_index i ON i.indrelid = m.oid
    JOIN pg_catalog.pg_class x ON x.oid = i.indexrelid
    JOIN pg_catalog.pg_am am ON am.oid = x.relam
    )
    (SELECT fact FROM expected EXCEPT ALL SELECT fact FROM actual)
    UNION ALL
    (SELECT fact FROM actual EXCEPT ALL SELECT fact FROM expected)
  ) THEN
    RAISE EXCEPTION USING ERRCODE = 'P0001', MESSAGE = 'Managed schema does not match the required prefix';
  END IF;
END;
$gs_shape$;
