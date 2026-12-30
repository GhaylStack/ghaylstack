DO $gs_shape$
BEGIN
  IF EXISTS (
    WITH managed AS (
      SELECT c.oid, c.relname, c.relkind, c.relpersistence, c.relispartition,
             c.relnamespace, c.relowner, c.relrowsecurity, c.relforcerowsecurity, c.relhasrules
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = 'tenant' AND c.relname = ANY(ARRAY['TenantExpiryNotices','TenantProvisioningSteps','TenantProvisionings','TenantThemes','Tenants']::pg_catalog.name[])
    ), expected(fact) AS (
      SELECT pg_catalog.jsonb_array_elements($gs_expected$[["t","TenantExpiryNotices",true],["c","TenantExpiryNotices",1,"Id","uuid",false,"","",null,true],["c","TenantExpiryNotices",2,"TenantId","character varying(64)",false,"","",null,true],["c","TenantExpiryNotices",3,"NoticeType","character varying(32)",false,"","",null,true],["c","TenantExpiryNotices",4,"ValidUptoUtc","timestamp with time zone",false,"","",null,true],["c","TenantExpiryNotices",5,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["k","TenantExpiryNotices","PK_TenantExpiryNotices","p",["Id"],null,true],["i","TenantExpiryNotices","PK_TenantExpiryNotices","btree",true,true,[["Id",0,"default"]],null,true],["i","TenantExpiryNotices","ux_tenant_expiry_notices_tenant_type_validupto","btree",true,false,[["TenantId",0,"default"],["NoticeType",0,"default"],["ValidUptoUtc",0,"default"]],null,true],["t","TenantProvisioningSteps",true],["c","TenantProvisioningSteps",1,"Id","uuid",false,"","",null,true],["c","TenantProvisioningSteps",2,"ProvisioningId","uuid",false,"","",null,true],["c","TenantProvisioningSteps",3,"Step","integer",false,"","",null,true],["c","TenantProvisioningSteps",4,"Status","integer",false,"","",null,true],["c","TenantProvisioningSteps",5,"Error","text",true,"","",null,true],["c","TenantProvisioningSteps",6,"StartedUtc","timestamp with time zone",true,"","",null,true],["c","TenantProvisioningSteps",7,"CompletedUtc","timestamp with time zone",true,"","",null,true],["k","TenantProvisioningSteps","PK_TenantProvisioningSteps","p",["Id"],null,true],["i","TenantProvisioningSteps","PK_TenantProvisioningSteps","btree",true,true,[["Id",0,"default"]],null,true],["k","TenantProvisioningSteps","FK_TenantProvisioningSteps_TenantProvisionings_ProvisioningId","f",["ProvisioningId"],["tenant","TenantProvisionings",["Id"],"c"],true],["i","TenantProvisioningSteps","IX_TenantProvisioningSteps_ProvisioningId","btree",false,false,[["ProvisioningId",0,"default"]],null,true],["t","TenantProvisionings",true],["c","TenantProvisionings",1,"Id","uuid",false,"","",null,true],["c","TenantProvisionings",2,"TenantId","text",false,"","",null,true],["c","TenantProvisionings",3,"CorrelationId","text",false,"","",null,true],["c","TenantProvisionings",4,"Status","integer",false,"","",null,true],["c","TenantProvisionings",5,"CurrentStep","text",true,"","",null,true],["c","TenantProvisionings",6,"Error","text",true,"","",null,true],["c","TenantProvisionings",7,"JobId","text",true,"","",null,true],["c","TenantProvisionings",8,"CreatedUtc","timestamp with time zone",false,"","",null,true],["c","TenantProvisionings",9,"StartedUtc","timestamp with time zone",true,"","",null,true],["c","TenantProvisionings",10,"CompletedUtc","timestamp with time zone",true,"","",null,true],["k","TenantProvisionings","PK_TenantProvisionings","p",["Id"],null,true],["i","TenantProvisionings","PK_TenantProvisionings","btree",true,true,[["Id",0,"default"]],null,true],["t","TenantThemes",true],["c","TenantThemes",1,"Id","uuid",false,"","",null,true],["c","TenantThemes",2,"TenantId","character varying(64)",false,"","",null,true],["c","TenantThemes",3,"PrimaryColor","character varying(9)",false,"","",null,true],["c","TenantThemes",4,"SecondaryColor","character varying(9)",false,"","",null,true],["c","TenantThemes",5,"TertiaryColor","character varying(9)",false,"","",null,true],["c","TenantThemes",6,"BackgroundColor","character varying(9)",false,"","",null,true],["c","TenantThemes",7,"SurfaceColor","character varying(9)",false,"","",null,true],["c","TenantThemes",8,"ErrorColor","character varying(9)",false,"","",null,true],["c","TenantThemes",9,"WarningColor","character varying(9)",false,"","",null,true],["c","TenantThemes",10,"SuccessColor","character varying(9)",false,"","",null,true],["c","TenantThemes",11,"InfoColor","character varying(9)",false,"","",null,true],["c","TenantThemes",12,"DarkPrimaryColor","character varying(9)",false,"","",null,true],["c","TenantThemes",13,"DarkSecondaryColor","character varying(9)",false,"","",null,true],["c","TenantThemes",14,"DarkTertiaryColor","character varying(9)",false,"","",null,true],["c","TenantThemes",15,"DarkBackgroundColor","character varying(9)",false,"","",null,true],["c","TenantThemes",16,"DarkSurfaceColor","character varying(9)",false,"","",null,true],["c","TenantThemes",17,"DarkErrorColor","character varying(9)",false,"","",null,true],["c","TenantThemes",18,"DarkWarningColor","character varying(9)",false,"","",null,true],["c","TenantThemes",19,"DarkSuccessColor","character varying(9)",false,"","",null,true],["c","TenantThemes",20,"DarkInfoColor","character varying(9)",false,"","",null,true],["c","TenantThemes",21,"LogoUrl","character varying(2048)",true,"","",null,true],["c","TenantThemes",22,"LogoDarkUrl","character varying(2048)",true,"","",null,true],["c","TenantThemes",23,"FaviconUrl","character varying(2048)",true,"","",null,true],["c","TenantThemes",24,"FontFamily","character varying(200)",false,"","",null,true],["c","TenantThemes",25,"HeadingFontFamily","character varying(200)",false,"","",null,true],["c","TenantThemes",26,"FontSizeBase","double precision",false,"","",null,true],["c","TenantThemes",27,"LineHeightBase","double precision",false,"","",null,true],["c","TenantThemes",28,"BorderRadius","character varying(20)",false,"","",null,true],["c","TenantThemes",29,"DefaultElevation","integer",false,"","",null,true],["c","TenantThemes",30,"IsDefault","boolean",false,"","",null,true],["c","TenantThemes",31,"CreatedOnUtc","timestamp with time zone",false,"","",null,true],["c","TenantThemes",32,"CreatedBy","character varying(256)",true,"","",null,true],["c","TenantThemes",33,"LastModifiedOnUtc","timestamp with time zone",true,"","",null,true],["c","TenantThemes",34,"LastModifiedBy","character varying(256)",true,"","",null,true],["k","TenantThemes","PK_TenantThemes","p",["Id"],null,true],["i","TenantThemes","PK_TenantThemes","btree",true,true,[["Id",0,"default"]],null,true],["i","TenantThemes","IX_TenantThemes_TenantId","btree",true,false,[["TenantId",0,"default"]],null,true],["t","Tenants",true],["c","Tenants",1,"Id","text",false,"","",null,true],["c","Tenants",2,"Identifier","text",false,"","",null,true],["c","Tenants",3,"Name","text",true,"","",null,true],["c","Tenants",4,"ConnectionString","text",false,"","",null,true],["c","Tenants",5,"AdminEmail","text",false,"","",null,true],["c","Tenants",6,"IsActive","boolean",false,"","",null,true],["c","Tenants",7,"ValidUpto","timestamp with time zone",false,"","",null,true],["c","Tenants",8,"Issuer","text",true,"","",null,true],["c","Tenants",9,"Plan","character varying(64)",true,"","",null,true],["c","Tenants",10,"QuotaLimits","jsonb",false,"","","'{}'::jsonb",true],["k","Tenants","PK_Tenants","p",["Id"],null,true],["i","Tenants","PK_Tenants","btree",true,true,[["Id",0,"default"]],null,true],["i","Tenants","IX_Tenants_Identifier","btree",true,false,[["Identifier",0,"default"]],null,true]]$gs_expected$::pg_catalog.jsonb)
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
