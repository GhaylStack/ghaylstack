DO $gs_shape$
BEGIN
  IF EXISTS (
    WITH managed AS (
      SELECT c.oid, c.relname, c.relkind, c.relpersistence, c.relispartition,
             c.relnamespace, c.relowner, c.relrowsecurity, c.relforcerowsecurity, c.relhasrules
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = 'tickets' AND c.relname = ANY(ARRAY['SlaHistory','SlaPolicies','SlaTargets','TicketComments','Tickets']::pg_catalog.name[])
    ), expected(fact) AS (
      SELECT pg_catalog.jsonb_array_elements($gs_expected$[["t","SlaHistory",true],["c","SlaHistory",1,"Id","uuid",false,"","",null,true],["c","SlaHistory",2,"TenantId","text",false,"","",null,true],["c","SlaHistory",3,"TicketId","uuid",false,"","",null,true],["c","SlaHistory",4,"Action","text",false,"","",null,true],["c","SlaHistory",5,"Target","text",true,"","",null,true],["c","SlaHistory",6,"AtUtc","timestamp with time zone",false,"","",null,true],["c","SlaHistory",7,"ActorId","uuid",true,"","",null,true],["c","SlaHistory",8,"RecipientId","uuid",true,"","",null,true],["k","SlaHistory","PK_SlaHistory","p",["Id"],null,true],["i","SlaHistory","PK_SlaHistory","btree",true,true,[["Id",0,"default"]],null,true],["k","SlaHistory","FK_SlaHistory_Tickets_TicketId","f",["TicketId"],["tickets","Tickets",["Id"],"c"],true],["i","SlaHistory","IX_SlaHistory_TenantId_TicketId_AtUtc","btree",false,false,[["TenantId",0,"default"],["TicketId",0,"default"],["AtUtc",0,"default"]],null,true],["i","SlaHistory","IX_SlaHistory_TicketId","btree",false,false,[["TicketId",0,"default"]],null,true],["t","SlaPolicies",true],["c","SlaPolicies",1,"Id","uuid",false,"","",null,true],["c","SlaPolicies",2,"TenantId","text",false,"","",null,true],["c","SlaPolicies",3,"Category","character varying(80)",false,"","",null,true],["c","SlaPolicies",4,"Priority","integer",false,"","",null,true],["c","SlaPolicies",5,"Name","character varying(160)",false,"","",null,true],["c","SlaPolicies",6,"Version","integer",false,"","",null,true],["c","SlaPolicies",7,"Current","boolean",false,"","",null,true],["c","SlaPolicies",8,"Active","boolean",false,"","",null,true],["c","SlaPolicies",9,"FirstResponseMinutes","integer",false,"","",null,true],["c","SlaPolicies",10,"ResolutionMinutes","integer",false,"","",null,true],["c","SlaPolicies",11,"UnitId","uuid",false,"","",null,true],["c","SlaPolicies",12,"Escalate","boolean",false,"","",null,true],["c","SlaPolicies",13,"FallbackUserId","uuid",true,"","",null,true],["c","SlaPolicies",14,"ChangedBy","uuid",false,"","",null,true],["c","SlaPolicies",15,"ChangedAtUtc","timestamp with time zone",false,"","",null,true],["k","SlaPolicies","PK_SlaPolicies","p",["Id"],null,true],["i","SlaPolicies","PK_SlaPolicies","btree",true,true,[["Id",0,"default"]],null,true],["i","SlaPolicies","IX_SlaPolicies_TenantId_Category_Priority","btree",true,false,[["TenantId",0,"default"],["Category",0,"default"],["Priority",0,"default"]],"(\"Current\" = true)",true],["i","SlaPolicies","IX_SlaPolicies_TenantId_Category_Priority_Version","btree",true,false,[["TenantId",0,"default"],["Category",0,"default"],["Priority",0,"default"],["Version",0,"default"]],null,true],["t","SlaTargets",true],["c","SlaTargets",1,"Id","uuid",false,"","",null,true],["c","SlaTargets",2,"TenantId","text",false,"","",null,true],["c","SlaTargets",3,"TicketId","uuid",false,"","",null,true],["c","SlaTargets",4,"Kind","text",false,"","",null,true],["c","SlaTargets",5,"DueAtUtc","timestamp with time zone",false,"","",null,true],["c","SlaTargets",6,"ActualAtUtc","timestamp with time zone",true,"","",null,true],["c","SlaTargets",7,"BreachedAtUtc","timestamp with time zone",true,"","",null,true],["c","SlaTargets",8,"NextCheckAtUtc","timestamp with time zone",true,"","",null,true],["c","SlaTargets",9,"Escalation","text",false,"","",null,true],["c","SlaTargets",10,"RecipientId","uuid",true,"","",null,true],["k","SlaTargets","PK_SlaTargets","p",["Id"],null,true],["i","SlaTargets","PK_SlaTargets","btree",true,true,[["Id",0,"default"]],null,true],["k","SlaTargets","FK_SlaTargets_Tickets_TicketId","f",["TicketId"],["tickets","Tickets",["Id"],"c"],true],["i","SlaTargets","IX_SlaTargets_TenantId_NextCheckAtUtc","btree",false,false,[["TenantId",0,"default"],["NextCheckAtUtc",0,"default"]],null,true],["i","SlaTargets","IX_SlaTargets_TenantId_TicketId_Kind","btree",true,false,[["TenantId",0,"default"],["TicketId",0,"default"],["Kind",0,"default"]],null,true],["i","SlaTargets","IX_SlaTargets_TicketId","btree",false,false,[["TicketId",0,"default"]],null,true],["t","TicketComments",true],["c","TicketComments",1,"Id","uuid",false,"","",null,true],["c","TicketComments",2,"TicketId","uuid",false,"","",null,true],["c","TicketComments",3,"AuthorUserId","uuid",false,"","",null,true],["c","TicketComments",4,"Body","character varying(8192)",false,"","",null,true],["c","TicketComments",5,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","TicketComments",6,"DeletedBy","character varying(64)",true,"","",null,true],["c","TicketComments",7,"DeletedOnUtc","timestamp with time zone",true,"","",null,true],["c","TicketComments",8,"IsDeleted","boolean",false,"","","false",true],["c","TicketComments",9,"TenantId","text",false,"","","''::text",true],["k","TicketComments","PK_TicketComments","p",["Id"],null,true],["i","TicketComments","PK_TicketComments","btree",true,true,[["Id",0,"default"]],null,true],["k","TicketComments","FK_TicketComments_Tickets_TicketId","f",["TicketId"],["tickets","Tickets",["Id"],"c"],true],["i","TicketComments","IX_TicketComments_IsDeleted","btree",false,false,[["IsDeleted",0,"default"]],null,true],["i","TicketComments","IX_TicketComments_TicketId","btree",false,false,[["TicketId",0,"default"]],null,true],["t","Tickets",true],["c","Tickets",1,"Id","uuid",false,"","",null,true],["c","Tickets",2,"Number","character varying(32)",false,"","",null,true],["c","Tickets",3,"Title","character varying(160)",false,"","",null,true],["c","Tickets",4,"Description","character varying(4096)",true,"","",null,true],["c","Tickets",5,"Status","character varying(32)",false,"","",null,true],["c","Tickets",6,"Priority","character varying(16)",false,"","",null,true],["c","Tickets",7,"ReporterUserId","uuid",false,"","",null,true],["c","Tickets",8,"AssignedToUserId","uuid",true,"","",null,true],["c","Tickets",9,"ResolutionNote","character varying(4096)",true,"","",null,true],["c","Tickets",10,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Tickets",11,"UpdatedAtUtc","timestamp with time zone",true,"","",null,true],["c","Tickets",12,"ResolvedAtUtc","timestamp with time zone",true,"","",null,true],["c","Tickets",13,"ClosedAtUtc","timestamp with time zone",true,"","",null,true],["c","Tickets",14,"DeletedBy","character varying(64)",true,"","",null,true],["c","Tickets",15,"DeletedOnUtc","timestamp with time zone",true,"","",null,true],["c","Tickets",16,"IsDeleted","boolean",false,"","","false",true],["c","Tickets",17,"TenantId","text",false,"","","''::text",true],["c","Tickets",18,"Category","character varying(80)",true,"","",null,true],["c","Tickets",19,"SlaPolicyId","uuid",true,"","",null,true],["c","Tickets",20,"SlaUnitId","uuid",true,"","",null,true],["c","Tickets",21,"SlaVersion","integer",true,"","",null,true],["k","Tickets","PK_Tickets","p",["Id"],null,true],["i","Tickets","PK_Tickets","btree",true,true,[["Id",0,"default"]],null,true],["k","Tickets","FK_Tickets_SlaPolicies_SlaPolicyId","f",["SlaPolicyId"],["tickets","SlaPolicies",["Id"],"r"],true],["i","Tickets","IX_Tickets_AssignedToUserId","btree",false,false,[["AssignedToUserId",0,"default"]],null,true],["i","Tickets","IX_Tickets_IsDeleted","btree",false,false,[["IsDeleted",0,"default"]],null,true],["i","Tickets","IX_Tickets_Number","btree",true,false,[["Number",0,"default"],["TenantId",0,"default"]],"(\"IsDeleted\" = false)",true],["i","Tickets","IX_Tickets_ReporterUserId","btree",false,false,[["ReporterUserId",0,"default"]],null,true],["i","Tickets","IX_Tickets_SlaPolicyId","btree",false,false,[["SlaPolicyId",0,"default"]],null,true],["i","Tickets","IX_Tickets_SlaUnitId","btree",false,false,[["SlaUnitId",0,"default"]],null,true],["i","Tickets","IX_Tickets_Status","btree",false,false,[["Status",0,"default"]],null,true]]$gs_expected$::pg_catalog.jsonb)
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
