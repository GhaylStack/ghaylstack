DO $gs_shape$
BEGIN
  IF EXISTS (
    WITH managed AS (
      SELECT c.oid, c.relname, c.relkind, c.relpersistence, c.relispartition,
             c.relnamespace, c.relowner, c.relrowsecurity, c.relforcerowsecurity, c.relhasrules
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = 'workflows' AND c.relname = ANY(ARRAY['Attachments','Decisions','Definitions','Delegations','Requests']::pg_catalog.name[])
    ), expected(fact) AS (
      SELECT pg_catalog.jsonb_array_elements($gs_expected$[["t","Attachments",true],["c","Attachments",1,"Id","uuid",false,"","",null,true],["c","Attachments",2,"TenantId","text",false,"","",null,true],["c","Attachments",3,"RequestId","uuid",false,"","",null,true],["c","Attachments",4,"FileId","uuid",false,"","",null,true],["c","Attachments",5,"CreatedOnUtc","timestamp with time zone",false,"","",null,true],["c","Attachments",6,"CreatedBy","text",true,"","",null,true],["c","Attachments",7,"LastModifiedOnUtc","timestamp with time zone",true,"","",null,true],["c","Attachments",8,"LastModifiedBy","text",true,"","",null,true],["k","Attachments","PK_Attachments","p",["Id"],null,true],["i","Attachments","PK_Attachments","btree",true,true,[["Id",0,"default"]],null,true],["k","Attachments","FK_Attachments_Requests_TenantId_RequestId","f",["TenantId","RequestId"],["workflows","Requests",["TenantId","Id"],"r"],true],["i","Attachments","IX_Attachments_TenantId_FileId","btree",true,false,[["TenantId",0,"default"],["FileId",0,"default"]],null,true],["i","Attachments","IX_Attachments_TenantId_RequestId","btree",false,false,[["TenantId",0,"default"],["RequestId",0,"default"]],null,true],["t","Decisions",true],["c","Decisions",1,"Id","uuid",false,"","",null,true],["c","Decisions",2,"TenantId","text",false,"","",null,true],["c","Decisions",3,"RequestId","uuid",false,"","",null,true],["c","Decisions",4,"Revision","integer",false,"","",null,true],["c","Decisions",5,"Action","text",false,"","",null,true],["c","Decisions",6,"Status","text",false,"","",null,true],["c","Decisions",7,"Step","integer",false,"","",null,true],["c","Decisions",8,"ActorId","uuid",false,"","",null,true],["c","Decisions",9,"GrantorId","uuid",true,"","",null,true],["c","Decisions",10,"DelegationId","uuid",true,"","",null,true],["c","Decisions",11,"Comment","text",true,"","",null,true],["c","Decisions",12,"At","timestamp with time zone",false,"","",null,true],["c","Decisions",13,"CreatedOnUtc","timestamp with time zone",false,"","",null,true],["c","Decisions",14,"CreatedBy","text",true,"","",null,true],["c","Decisions",15,"LastModifiedOnUtc","timestamp with time zone",true,"","",null,true],["c","Decisions",16,"LastModifiedBy","text",true,"","",null,true],["k","Decisions","PK_Decisions","p",["Id"],null,true],["i","Decisions","PK_Decisions","btree",true,true,[["Id",0,"default"]],null,true],["k","Decisions","FK_Decisions_Requests_TenantId_RequestId","f",["TenantId","RequestId"],["workflows","Requests",["TenantId","Id"],"r"],true],["i","Decisions","IX_Decisions_TenantId_RequestId_Revision","btree",true,false,[["TenantId",0,"default"],["RequestId",0,"default"],["Revision",0,"default"]],null,true],["t","Definitions",true],["c","Definitions",1,"Id","uuid",false,"","",null,true],["c","Definitions",2,"TenantId","text",false,"","",null,true],["c","Definitions",3,"FamilyId","uuid",false,"","",null,true],["c","Definitions",4,"Version","integer",false,"","",null,true],["c","Definitions",5,"UnitId","uuid",false,"","",null,true],["c","Definitions",6,"Name","text",false,"","",null,true],["c","Definitions",7,"PreventSelfApproval","boolean",false,"","",null,true],["c","Definitions",8,"Active","boolean",false,"","",null,true],["c","Definitions",9,"StepsJson","jsonb",false,"","",null,true],["c","Definitions",10,"CreatedOnUtc","timestamp with time zone",false,"","",null,true],["c","Definitions",11,"CreatedBy","text",true,"","",null,true],["c","Definitions",12,"LastModifiedOnUtc","timestamp with time zone",true,"","",null,true],["c","Definitions",13,"LastModifiedBy","text",true,"","",null,true],["k","Definitions","PK_Definitions","p",["Id"],null,true],["i","Definitions","PK_Definitions","btree",true,true,[["Id",0,"default"]],null,true],["k","Definitions","AK_Definitions_TenantId_Id","u",["TenantId","Id"],null,true],["i","Definitions","AK_Definitions_TenantId_Id","btree",true,false,[["TenantId",0,"default"],["Id",0,"default"]],null,true],["i","Definitions","IX_Definitions_TenantId_FamilyId","btree",true,false,[["TenantId",0,"default"],["FamilyId",0,"default"]],"(\"Active\" = true)",true],["i","Definitions","IX_Definitions_TenantId_FamilyId_Version","btree",true,false,[["TenantId",0,"default"],["FamilyId",0,"default"],["Version",0,"default"]],null,true],["t","Delegations",true],["c","Delegations",1,"Id","uuid",false,"","",null,true],["c","Delegations",2,"TenantId","text",false,"","",null,true],["c","Delegations",3,"UnitId","uuid",false,"","",null,true],["c","Delegations",4,"GrantorId","uuid",false,"","",null,true],["c","Delegations",5,"DelegateId","uuid",false,"","",null,true],["c","Delegations",6,"Permission","text",false,"","",null,true],["c","Delegations",7,"StartsAt","timestamp with time zone",false,"","",null,true],["c","Delegations",8,"EndsAt","timestamp with time zone",false,"","",null,true],["c","Delegations",9,"RevokedAt","timestamp with time zone",true,"","",null,true],["c","Delegations",10,"CreatedOnUtc","timestamp with time zone",false,"","",null,true],["c","Delegations",11,"CreatedBy","text",true,"","",null,true],["c","Delegations",12,"LastModifiedOnUtc","timestamp with time zone",true,"","",null,true],["c","Delegations",13,"LastModifiedBy","text",true,"","",null,true],["k","Delegations","PK_Delegations","p",["Id"],null,true],["i","Delegations","PK_Delegations","btree",true,true,[["Id",0,"default"]],null,true],["i","Delegations","IX_Delegations_TenantId_DelegateId_UnitId","btree",false,false,[["TenantId",0,"default"],["DelegateId",0,"default"],["UnitId",0,"default"]],null,true],["t","Requests",true],["c","Requests",1,"Id","uuid",false,"","",null,true],["c","Requests",2,"TenantId","text",false,"","",null,true],["c","Requests",3,"VersionId","uuid",false,"","",null,true],["c","Requests",4,"UnitId","uuid",false,"","",null,true],["c","Requests",5,"RequesterId","uuid",false,"","",null,true],["c","Requests",6,"Subject","text",false,"","",null,true],["c","Requests",7,"SourceType","text",true,"","",null,true],["c","Requests",8,"SourceId","text",true,"","",null,true],["c","Requests",9,"Status","text",false,"","",null,true],["c","Requests",10,"Step","integer",false,"","",null,true],["c","Requests",11,"Revision","integer",false,"","",null,true],["c","Requests",12,"CreatedOnUtc","timestamp with time zone",false,"","",null,true],["c","Requests",13,"CreatedBy","text",true,"","",null,true],["c","Requests",14,"LastModifiedOnUtc","timestamp with time zone",true,"","",null,true],["c","Requests",15,"LastModifiedBy","text",true,"","",null,true],["k","Requests","PK_Requests","p",["Id"],null,true],["i","Requests","PK_Requests","btree",true,true,[["Id",0,"default"]],null,true],["k","Requests","AK_Requests_TenantId_Id","u",["TenantId","Id"],null,true],["i","Requests","AK_Requests_TenantId_Id","btree",true,false,[["TenantId",0,"default"],["Id",0,"default"]],null,true],["k","Requests","FK_Requests_Definitions_TenantId_VersionId","f",["TenantId","VersionId"],["workflows","Definitions",["TenantId","Id"],"r"],true],["i","Requests","IX_Requests_TenantId_RequesterId","btree",false,false,[["TenantId",0,"default"],["RequesterId",0,"default"]],null,true],["i","Requests","IX_Requests_TenantId_Status","btree",false,false,[["TenantId",0,"default"],["Status",0,"default"]],null,true],["i","Requests","IX_Requests_TenantId_VersionId","btree",false,false,[["TenantId",0,"default"],["VersionId",0,"default"]],null,true]]$gs_expected$::pg_catalog.jsonb)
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
