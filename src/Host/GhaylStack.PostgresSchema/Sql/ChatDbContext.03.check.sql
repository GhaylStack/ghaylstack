DO $gs_shape$
BEGIN
  IF EXISTS (
    WITH managed AS (
      SELECT c.oid, c.relname, c.relkind, c.relpersistence, c.relispartition,
             c.relnamespace, c.relowner, c.relrowsecurity, c.relforcerowsecurity, c.relhasrules
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = 'chat' AND c.relname = ANY(ARRAY['ChannelMembers','Channels','MessageAttachments','MessageMentions','MessageReactions','Messages']::pg_catalog.name[])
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
    SELECT 1 WHERE NOT EXISTS (
      SELECT FROM pg_catalog.jsonb_array_elements($gs_expected$[[["t","ChannelMembers",true],["c","ChannelMembers",1,"Id","uuid",false,"","",null,true],["c","ChannelMembers",2,"ChannelId","uuid",false,"","",null,true],["c","ChannelMembers",3,"UserId","character varying(64)",false,"","",null,true],["c","ChannelMembers",4,"Role","integer",false,"","",null,true],["c","ChannelMembers",5,"JoinedAtUtc","timestamp with time zone",false,"","",null,true],["c","ChannelMembers",6,"LastReadMessageId","uuid",true,"","",null,true],["c","ChannelMembers",7,"IsMuted","boolean",false,"","",null,true],["k","ChannelMembers","PK_ChannelMembers","p",["Id"],null,true],["i","ChannelMembers","PK_ChannelMembers","btree",true,true,[["Id",0,"default"]],null,true],["k","ChannelMembers","FK_ChannelMembers_Channels_ChannelId","f",["ChannelId"],["chat","Channels",["Id"],"c"],true],["i","ChannelMembers","IX_ChannelMembers_ChannelId","btree",false,false,[["ChannelId",0,"default"]],null,true],["i","ChannelMembers","IX_ChannelMembers_UserId","btree",false,false,[["UserId",0,"default"]],null,true],["i","ChannelMembers","IX_ChannelMembers_UserId_ChannelId","btree",true,false,[["UserId",0,"default"],["ChannelId",0,"default"]],null,true],["t","Channels",true],["c","Channels",1,"Id","uuid",false,"","",null,true],["c","Channels",2,"Type","integer",false,"","",null,true],["c","Channels",3,"Name","character varying(200)",true,"","",null,true],["c","Channels",4,"Slug","character varying(220)",true,"","",null,true],["c","Channels",5,"Description","character varying(2000)",true,"","",null,true],["c","Channels",6,"IsPrivate","boolean",false,"","",null,true],["c","Channels",7,"DirectKey","character varying(80)",true,"","",null,true],["c","Channels",8,"CreatedByUserId","character varying(64)",false,"","",null,true],["c","Channels",9,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Channels",10,"UpdatedAtUtc","timestamp with time zone",true,"","",null,true],["c","Channels",11,"LastMessageAtUtc","timestamp with time zone",true,"","",null,true],["c","Channels",12,"IsDeleted","boolean",false,"","",null,true],["c","Channels",13,"DeletedOnUtc","timestamp with time zone",true,"","",null,true],["c","Channels",14,"DeletedBy","character varying(64)",true,"","",null,true],["k","Channels","PK_Channels","p",["Id"],null,true],["i","Channels","PK_Channels","btree",true,true,[["Id",0,"default"]],null,true],["i","Channels","IX_Channels_DirectKey","btree",true,false,[["DirectKey",0,"default"]],"((\"Type\" = 0) AND (\"IsDeleted\" = false))",true],["i","Channels","IX_Channels_IsDeleted","btree",false,false,[["IsDeleted",0,"default"]],null,true],["i","Channels","IX_Channels_Slug","btree",true,false,[["Slug",0,"default"]],"((\"Slug\" IS NOT NULL) AND (\"IsDeleted\" = false))",true],["t","MessageAttachments",true],["c","MessageAttachments",1,"Id","uuid",false,"","",null,true],["c","MessageAttachments",2,"MessageId","uuid",false,"","",null,true],["c","MessageAttachments",3,"FileAssetId","uuid",true,"","",null,true],["c","MessageAttachments",4,"Url","character varying(2048)",false,"","",null,true],["c","MessageAttachments",5,"ContentType","character varying(255)",false,"","",null,true],["c","MessageAttachments",6,"OriginalFileName","character varying(512)",false,"","",null,true],["c","MessageAttachments",7,"SizeBytes","bigint",false,"","",null,true],["k","MessageAttachments","PK_MessageAttachments","p",["Id"],null,true],["i","MessageAttachments","PK_MessageAttachments","btree",true,true,[["Id",0,"default"]],null,true],["k","MessageAttachments","FK_MessageAttachments_Messages_MessageId","f",["MessageId"],["chat","Messages",["Id"],"c"],true],["i","MessageAttachments","IX_MessageAttachments_MessageId","btree",false,false,[["MessageId",0,"default"]],null,true],["t","MessageMentions",true],["c","MessageMentions",1,"Id","uuid",false,"","",null,true],["c","MessageMentions",2,"MessageId","uuid",false,"","",null,true],["c","MessageMentions",3,"MentionedUserId","character varying(64)",false,"","",null,true],["c","MessageMentions",4,"StartIndex","integer",false,"","",null,true],["c","MessageMentions",5,"Length","integer",false,"","",null,true],["k","MessageMentions","PK_MessageMentions","p",["Id"],null,true],["i","MessageMentions","PK_MessageMentions","btree",true,true,[["Id",0,"default"]],null,true],["k","MessageMentions","FK_MessageMentions_Messages_MessageId","f",["MessageId"],["chat","Messages",["Id"],"c"],true],["i","MessageMentions","IX_MessageMentions_MentionedUserId","btree",false,false,[["MentionedUserId",0,"default"]],null,true],["i","MessageMentions","IX_MessageMentions_MessageId","btree",false,false,[["MessageId",0,"default"]],null,true],["t","MessageReactions",true],["c","MessageReactions",1,"Id","uuid",false,"","",null,true],["c","MessageReactions",2,"MessageId","uuid",false,"","",null,true],["c","MessageReactions",3,"UserId","character varying(64)",false,"","",null,true],["c","MessageReactions",4,"Emoji","character varying(64)",false,"","",null,true],["c","MessageReactions",5,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["k","MessageReactions","PK_MessageReactions","p",["Id"],null,true],["i","MessageReactions","PK_MessageReactions","btree",true,true,[["Id",0,"default"]],null,true],["k","MessageReactions","FK_MessageReactions_Messages_MessageId","f",["MessageId"],["chat","Messages",["Id"],"c"],true],["i","MessageReactions","UX_MessageReactions_Message_User_Emoji","btree",true,false,[["MessageId",0,"default"],["UserId",0,"default"],["Emoji",0,"default"]],null,true],["t","Messages",true],["c","Messages",1,"Id","uuid",false,"","",null,true],["c","Messages",2,"ChannelId","uuid",false,"","",null,true],["c","Messages",3,"AuthorUserId","character varying(64)",false,"","",null,true],["c","Messages",4,"Body","text",true,"","",null,true],["c","Messages",5,"ParentMessageId","uuid",true,"","",null,true],["c","Messages",6,"ReplyCount","integer",false,"","",null,true],["c","Messages",7,"EditedAtUtc","timestamp with time zone",true,"","",null,true],["c","Messages",8,"DeletedAtUtc","timestamp with time zone",true,"","",null,true],["c","Messages",9,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["k","Messages","PK_Messages","p",["Id"],null,true],["i","Messages","PK_Messages","btree",true,true,[["Id",0,"default"]],null,true],["k","Messages","FK_Messages_Channels_ChannelId","f",["ChannelId"],["chat","Channels",["Id"],"c"],true],["i","Messages","IX_Messages_ChannelId_Id","btree",false,false,[["ChannelId",0,"default"],["Id",3,"default"]],null,true],["i","Messages","IX_Messages_ParentMessageId","btree",false,false,[["ParentMessageId",0,"default"]],"(\"ParentMessageId\" IS NOT NULL)",true]],[["t","ChannelMembers",true],["c","ChannelMembers",1,"Id","uuid",false,"","",null,true],["c","ChannelMembers",2,"ChannelId","uuid",false,"","",null,true],["c","ChannelMembers",3,"UserId","character varying(64)",false,"","",null,true],["c","ChannelMembers",4,"Role","integer",false,"","",null,true],["c","ChannelMembers",5,"JoinedAtUtc","timestamp with time zone",false,"","",null,true],["c","ChannelMembers",6,"LastReadMessageId","uuid",true,"","",null,true],["c","ChannelMembers",7,"IsMuted","boolean",false,"","","false",true],["k","ChannelMembers","PK_ChannelMembers","p",["Id"],null,true],["i","ChannelMembers","PK_ChannelMembers","btree",true,true,[["Id",0,"default"]],null,true],["k","ChannelMembers","FK_ChannelMembers_Channels_ChannelId","f",["ChannelId"],["chat","Channels",["Id"],"c"],true],["i","ChannelMembers","IX_ChannelMembers_ChannelId","btree",false,false,[["ChannelId",0,"default"]],null,true],["i","ChannelMembers","IX_ChannelMembers_UserId","btree",false,false,[["UserId",0,"default"]],null,true],["i","ChannelMembers","IX_ChannelMembers_UserId_ChannelId","btree",true,false,[["UserId",0,"default"],["ChannelId",0,"default"]],null,true],["t","Channels",true],["c","Channels",1,"Id","uuid",false,"","",null,true],["c","Channels",2,"Type","integer",false,"","",null,true],["c","Channels",3,"Name","character varying(200)",true,"","",null,true],["c","Channels",4,"Slug","character varying(220)",true,"","",null,true],["c","Channels",5,"Description","character varying(2000)",true,"","",null,true],["c","Channels",6,"IsPrivate","boolean",false,"","",null,true],["c","Channels",7,"DirectKey","character varying(80)",true,"","",null,true],["c","Channels",8,"CreatedByUserId","character varying(64)",false,"","",null,true],["c","Channels",9,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Channels",10,"UpdatedAtUtc","timestamp with time zone",true,"","",null,true],["c","Channels",11,"LastMessageAtUtc","timestamp with time zone",true,"","",null,true],["c","Channels",12,"IsDeleted","boolean",false,"","",null,true],["c","Channels",13,"DeletedOnUtc","timestamp with time zone",true,"","",null,true],["c","Channels",14,"DeletedBy","character varying(64)",true,"","",null,true],["k","Channels","PK_Channels","p",["Id"],null,true],["i","Channels","PK_Channels","btree",true,true,[["Id",0,"default"]],null,true],["i","Channels","IX_Channels_DirectKey","btree",true,false,[["DirectKey",0,"default"]],"((\"Type\" = 0) AND (\"IsDeleted\" = false))",true],["i","Channels","IX_Channels_IsDeleted","btree",false,false,[["IsDeleted",0,"default"]],null,true],["i","Channels","IX_Channels_Slug","btree",true,false,[["Slug",0,"default"]],"((\"Slug\" IS NOT NULL) AND (\"IsDeleted\" = false))",true],["t","MessageAttachments",true],["c","MessageAttachments",1,"Id","uuid",false,"","",null,true],["c","MessageAttachments",2,"MessageId","uuid",false,"","",null,true],["c","MessageAttachments",3,"FileAssetId","uuid",true,"","",null,true],["c","MessageAttachments",4,"Url","character varying(2048)",false,"","",null,true],["c","MessageAttachments",5,"ContentType","character varying(255)",false,"","",null,true],["c","MessageAttachments",6,"OriginalFileName","character varying(512)",false,"","",null,true],["c","MessageAttachments",7,"SizeBytes","bigint",false,"","",null,true],["k","MessageAttachments","PK_MessageAttachments","p",["Id"],null,true],["i","MessageAttachments","PK_MessageAttachments","btree",true,true,[["Id",0,"default"]],null,true],["k","MessageAttachments","FK_MessageAttachments_Messages_MessageId","f",["MessageId"],["chat","Messages",["Id"],"c"],true],["i","MessageAttachments","IX_MessageAttachments_MessageId","btree",false,false,[["MessageId",0,"default"]],null,true],["t","MessageMentions",true],["c","MessageMentions",1,"Id","uuid",false,"","",null,true],["c","MessageMentions",2,"MessageId","uuid",false,"","",null,true],["c","MessageMentions",3,"MentionedUserId","character varying(64)",false,"","",null,true],["c","MessageMentions",4,"StartIndex","integer",false,"","",null,true],["c","MessageMentions",5,"Length","integer",false,"","",null,true],["k","MessageMentions","PK_MessageMentions","p",["Id"],null,true],["i","MessageMentions","PK_MessageMentions","btree",true,true,[["Id",0,"default"]],null,true],["k","MessageMentions","FK_MessageMentions_Messages_MessageId","f",["MessageId"],["chat","Messages",["Id"],"c"],true],["i","MessageMentions","IX_MessageMentions_MentionedUserId","btree",false,false,[["MentionedUserId",0,"default"]],null,true],["i","MessageMentions","IX_MessageMentions_MessageId","btree",false,false,[["MessageId",0,"default"]],null,true],["t","MessageReactions",true],["c","MessageReactions",1,"Id","uuid",false,"","",null,true],["c","MessageReactions",2,"MessageId","uuid",false,"","",null,true],["c","MessageReactions",3,"UserId","character varying(64)",false,"","",null,true],["c","MessageReactions",4,"Emoji","character varying(64)",false,"","",null,true],["c","MessageReactions",5,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["k","MessageReactions","PK_MessageReactions","p",["Id"],null,true],["i","MessageReactions","PK_MessageReactions","btree",true,true,[["Id",0,"default"]],null,true],["k","MessageReactions","FK_MessageReactions_Messages_MessageId","f",["MessageId"],["chat","Messages",["Id"],"c"],true],["i","MessageReactions","UX_MessageReactions_Message_User_Emoji","btree",true,false,[["MessageId",0,"default"],["UserId",0,"default"],["Emoji",0,"default"]],null,true],["t","Messages",true],["c","Messages",1,"Id","uuid",false,"","",null,true],["c","Messages",2,"ChannelId","uuid",false,"","",null,true],["c","Messages",3,"AuthorUserId","character varying(64)",false,"","",null,true],["c","Messages",4,"Body","text",true,"","",null,true],["c","Messages",5,"ParentMessageId","uuid",true,"","",null,true],["c","Messages",6,"ReplyCount","integer",false,"","",null,true],["c","Messages",7,"EditedAtUtc","timestamp with time zone",true,"","",null,true],["c","Messages",8,"DeletedAtUtc","timestamp with time zone",true,"","",null,true],["c","Messages",9,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["k","Messages","PK_Messages","p",["Id"],null,true],["i","Messages","PK_Messages","btree",true,true,[["Id",0,"default"]],null,true],["k","Messages","FK_Messages_Channels_ChannelId","f",["ChannelId"],["chat","Channels",["Id"],"c"],true],["i","Messages","IX_Messages_ChannelId_Id","btree",false,false,[["ChannelId",0,"default"],["Id",3,"default"]],null,true],["i","Messages","IX_Messages_ParentMessageId","btree",false,false,[["ParentMessageId",0,"default"]],"(\"ParentMessageId\" IS NOT NULL)",true]]]$gs_expected$::pg_catalog.jsonb) AS candidate(facts)
      WHERE NOT EXISTS (
        (SELECT fact FROM pg_catalog.jsonb_array_elements(candidate.facts) AS e(fact)
         EXCEPT ALL SELECT fact FROM actual)
        UNION ALL
        (SELECT fact FROM actual
         EXCEPT ALL SELECT fact FROM pg_catalog.jsonb_array_elements(candidate.facts) AS e(fact))
      )
    )
  ) THEN
    RAISE EXCEPTION USING ERRCODE = 'P0001', MESSAGE = 'Managed schema does not match the required prefix';
  END IF;
END;
$gs_shape$;
