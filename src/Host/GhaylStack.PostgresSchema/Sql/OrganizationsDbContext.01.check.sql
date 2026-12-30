DO $gs_shape$
BEGIN
  IF EXISTS (
    WITH managed AS (
      SELECT c.oid, c.relname, c.relkind, c.relpersistence, c.relispartition,
             c.relnamespace, c.relowner, c.relrowsecurity, c.relforcerowsecurity, c.relhasrules
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = 'organizations' AND c.relname = ANY(ARRAY['Grants','History','Memberships','UnitTypes','Units']::pg_catalog.name[])
    ), expected(fact) AS (
      SELECT pg_catalog.jsonb_array_elements($gs_expected$[["t","Grants",true],["c","Grants",1,"Id","uuid",false,"","",null,true],["c","Grants",2,"TenantId","text",false,"","",null,true],["c","Grants",3,"OrganizationUnitId","uuid",false,"","",null,true],["c","Grants",4,"UserId","uuid",false,"","",null,true],["c","Grants",5,"Permission","text",false,"","",null,true],["c","Grants",6,"IncludeDescendants","boolean",false,"","",null,true],["c","Grants",7,"ValidFromUtc","timestamp with time zone",false,"","",null,true],["c","Grants",8,"ValidUntilUtc","timestamp with time zone",true,"","",null,true],["c","Grants",9,"RevokedOnUtc","timestamp with time zone",true,"","",null,true],["c","Grants",10,"CreatedOnUtc","timestamp with time zone",false,"","",null,true],["c","Grants",11,"CreatedBy","text",true,"","",null,true],["c","Grants",12,"LastModifiedOnUtc","timestamp with time zone",true,"","",null,true],["c","Grants",13,"LastModifiedBy","text",true,"","",null,true],["k","Grants","PK_Grants","p",["Id"],null,true],["i","Grants","PK_Grants","btree",true,true,[["Id",0,"default"]],null,true],["k","Grants","FK_Grants_Units_TenantId_OrganizationUnitId","f",["TenantId","OrganizationUnitId"],["organizations","Units",["TenantId","Id"],"r"],true],["i","Grants","IX_Grants_TenantId_OrganizationUnitId","btree",false,false,[["TenantId",0,"default"],["OrganizationUnitId",0,"default"]],null,true],["i","Grants","IX_Grants_TenantId_UserId_Permission","btree",false,false,[["TenantId",0,"default"],["UserId",0,"default"],["Permission",0,"default"]],null,true],["t","History",true],["c","History",1,"Id","uuid",false,"","",null,true],["c","History",2,"TenantId","text",false,"","",null,true],["c","History",3,"OrganizationUnitId","uuid",false,"","",null,true],["c","History",4,"Action","text",false,"","",null,true],["c","History",5,"SubjectId","uuid",true,"","",null,true],["c","History",6,"PreviousParentId","uuid",true,"","",null,true],["c","History",7,"NewParentId","uuid",true,"","",null,true],["c","History",8,"CreatedOnUtc","timestamp with time zone",false,"","",null,true],["c","History",9,"CreatedBy","text",true,"","",null,true],["c","History",10,"LastModifiedOnUtc","timestamp with time zone",true,"","",null,true],["c","History",11,"LastModifiedBy","text",true,"","",null,true],["k","History","PK_History","p",["Id"],null,true],["i","History","PK_History","btree",true,true,[["Id",0,"default"]],null,true],["k","History","FK_History_Units_TenantId_OrganizationUnitId","f",["TenantId","OrganizationUnitId"],["organizations","Units",["TenantId","Id"],"r"],true],["i","History","IX_History_TenantId_OrganizationUnitId","btree",false,false,[["TenantId",0,"default"],["OrganizationUnitId",0,"default"]],null,true],["t","Memberships",true],["c","Memberships",1,"Id","uuid",false,"","",null,true],["c","Memberships",2,"TenantId","text",false,"","",null,true],["c","Memberships",3,"OrganizationUnitId","uuid",false,"","",null,true],["c","Memberships",4,"UserId","uuid",false,"","",null,true],["c","Memberships",5,"IsPrimary","boolean",false,"","",null,true],["c","Memberships",6,"ValidFromUtc","timestamp with time zone",false,"","",null,true],["c","Memberships",7,"ValidUntilUtc","timestamp with time zone",true,"","",null,true],["c","Memberships",8,"EndedOnUtc","timestamp with time zone",true,"","",null,true],["c","Memberships",9,"CreatedOnUtc","timestamp with time zone",false,"","",null,true],["c","Memberships",10,"CreatedBy","text",true,"","",null,true],["c","Memberships",11,"LastModifiedOnUtc","timestamp with time zone",true,"","",null,true],["c","Memberships",12,"LastModifiedBy","text",true,"","",null,true],["k","Memberships","PK_Memberships","p",["Id"],null,true],["i","Memberships","PK_Memberships","btree",true,true,[["Id",0,"default"]],null,true],["k","Memberships","FK_Memberships_Units_TenantId_OrganizationUnitId","f",["TenantId","OrganizationUnitId"],["organizations","Units",["TenantId","Id"],"r"],true],["i","Memberships","IX_Memberships_TenantId_OrganizationUnitId","btree",false,false,[["TenantId",0,"default"],["OrganizationUnitId",0,"default"]],null,true],["i","Memberships","IX_Memberships_TenantId_UserId","btree",false,false,[["TenantId",0,"default"],["UserId",0,"default"]],null,true],["t","UnitTypes",true],["c","UnitTypes",1,"Id","uuid",false,"","",null,true],["c","UnitTypes",2,"TenantId","text",false,"","",null,true],["c","UnitTypes",3,"Name","text",false,"","",null,true],["c","UnitTypes",4,"ArabicName","text",true,"","",null,true],["c","UnitTypes",5,"CreatedOnUtc","timestamp with time zone",false,"","",null,true],["c","UnitTypes",6,"CreatedBy","text",true,"","",null,true],["c","UnitTypes",7,"LastModifiedOnUtc","timestamp with time zone",true,"","",null,true],["c","UnitTypes",8,"LastModifiedBy","text",true,"","",null,true],["k","UnitTypes","PK_UnitTypes","p",["Id"],null,true],["i","UnitTypes","PK_UnitTypes","btree",true,true,[["Id",0,"default"]],null,true],["k","UnitTypes","AK_UnitTypes_TenantId_Id","u",["TenantId","Id"],null,true],["i","UnitTypes","AK_UnitTypes_TenantId_Id","btree",true,false,[["TenantId",0,"default"],["Id",0,"default"]],null,true],["i","UnitTypes","IX_UnitTypes_TenantId_Name","btree",true,false,[["TenantId",0,"default"],["Name",0,"default"]],null,true],["t","Units",true],["c","Units",1,"Id","uuid",false,"","",null,true],["c","Units",2,"TenantId","text",false,"","",null,true],["c","Units",3,"ParentId","uuid",true,"","",null,true],["c","Units",4,"TypeId","uuid",false,"","",null,true],["c","Units",5,"Code","text",false,"","",null,true],["c","Units",6,"Name","text",false,"","",null,true],["c","Units",7,"ArabicName","text",true,"","",null,true],["c","Units",8,"Description","text",true,"","",null,true],["c","Units",9,"IsActive","boolean",false,"","",null,true],["c","Units",10,"SortOrder","integer",false,"","",null,true],["c","Units",11,"CreatedOnUtc","timestamp with time zone",false,"","",null,true],["c","Units",12,"CreatedBy","text",true,"","",null,true],["c","Units",13,"LastModifiedOnUtc","timestamp with time zone",true,"","",null,true],["c","Units",14,"LastModifiedBy","text",true,"","",null,true],["k","Units","PK_Units","p",["Id"],null,true],["i","Units","PK_Units","btree",true,true,[["Id",0,"default"]],null,true],["k","Units","AK_Units_TenantId_Id","u",["TenantId","Id"],null,true],["i","Units","AK_Units_TenantId_Id","btree",true,false,[["TenantId",0,"default"],["Id",0,"default"]],null,true],["k","Units","FK_Units_UnitTypes_TenantId_TypeId","f",["TenantId","TypeId"],["organizations","UnitTypes",["TenantId","Id"],"r"],true],["k","Units","FK_Units_Units_TenantId_ParentId","f",["TenantId","ParentId"],["organizations","Units",["TenantId","Id"],"r"],true],["i","Units","IX_Units_TenantId_Code","btree",true,false,[["TenantId",0,"default"],["Code",0,"default"]],null,true],["i","Units","IX_Units_TenantId_ParentId","btree",false,false,[["TenantId",0,"default"],["ParentId",0,"default"]],null,true],["i","Units","IX_Units_TenantId_TypeId","btree",false,false,[["TenantId",0,"default"],["TypeId",0,"default"]],null,true]]$gs_expected$::pg_catalog.jsonb)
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
