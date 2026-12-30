DO $gs_shape$
BEGIN
  IF EXISTS (
    WITH managed AS (
      SELECT c.oid, c.relname, c.relkind, c.relpersistence, c.relispartition,
             c.relnamespace, c.relowner, c.relrowsecurity, c.relforcerowsecurity, c.relhasrules
      FROM pg_catalog.pg_class c
      JOIN pg_catalog.pg_namespace n ON n.oid = c.relnamespace
      WHERE n.nspname = 'catalog' AND c.relname = ANY(ARRAY['Brands','Categories','ProductImages','Products']::pg_catalog.name[])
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
      SELECT FROM pg_catalog.jsonb_array_elements($gs_expected$[[["t","Brands",true],["c","Brands",1,"Id","uuid",false,"","",null,true],["c","Brands",2,"Name","character varying(128)",false,"","",null,true],["c","Brands",3,"Slug","character varying(160)",false,"","",null,true],["c","Brands",4,"Description","character varying(1024)",true,"","",null,true],["c","Brands",5,"LogoUrl","character varying(512)",true,"","",null,true],["c","Brands",6,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Brands",7,"UpdatedAtUtc","timestamp with time zone",true,"","",null,true],["c","Brands",8,"DeletedBy","character varying(64)",true,"","",null,true],["c","Brands",9,"DeletedOnUtc","timestamp with time zone",true,"","",null,true],["c","Brands",10,"IsDeleted","boolean",false,"","","false",true],["k","Brands","PK_Brands","p",["Id"],null,true],["i","Brands","PK_Brands","btree",true,true,[["Id",0,"default"]],null,true],["i","Brands","IX_Brands_IsDeleted","btree",false,false,[["IsDeleted",0,"default"]],null,true],["i","Brands","IX_Brands_Slug","btree",true,false,[["Slug",0,"default"]],"(\"IsDeleted\" = false)",true],["t","Categories",true],["c","Categories",1,"Id","uuid",false,"","",null,true],["c","Categories",2,"Name","character varying(128)",false,"","",null,true],["c","Categories",3,"Slug","character varying(160)",false,"","",null,true],["c","Categories",4,"Description","character varying(1024)",true,"","",null,true],["c","Categories",5,"ParentCategoryId","uuid",true,"","",null,true],["c","Categories",6,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Categories",7,"UpdatedAtUtc","timestamp with time zone",true,"","",null,true],["c","Categories",8,"DeletedBy","character varying(64)",true,"","",null,true],["c","Categories",9,"DeletedOnUtc","timestamp with time zone",true,"","",null,true],["c","Categories",10,"IsDeleted","boolean",false,"","","false",true],["k","Categories","PK_Categories","p",["Id"],null,true],["i","Categories","PK_Categories","btree",true,true,[["Id",0,"default"]],null,true],["i","Categories","IX_Categories_IsDeleted","btree",false,false,[["IsDeleted",0,"default"]],null,true],["i","Categories","IX_Categories_ParentCategoryId","btree",false,false,[["ParentCategoryId",0,"default"]],null,true],["i","Categories","IX_Categories_Slug","btree",true,false,[["Slug",0,"default"]],"(\"IsDeleted\" = false)",true],["t","Products",true],["c","Products",1,"Id","uuid",false,"","",null,true],["c","Products",2,"Sku","character varying(64)",false,"","",null,true],["c","Products",3,"Name","character varying(200)",false,"","",null,true],["c","Products",4,"Slug","character varying(220)",false,"","",null,true],["c","Products",5,"Description","character varying(4000)",true,"","",null,true],["c","Products",6,"BrandId","uuid",false,"","",null,true],["c","Products",7,"CategoryId","uuid",false,"","",null,true],["c","Products",8,"PriceAmount","numeric(18,4)",false,"","",null,true],["c","Products",9,"PriceCurrency","character varying(3)",false,"","",null,true],["c","Products",10,"Stock","integer",false,"","",null,true],["c","Products",11,"IsActive","boolean",false,"","",null,true],["c","Products",12,"ImageUrl","character varying(512)",true,"","",null,true],["c","Products",13,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Products",14,"UpdatedAtUtc","timestamp with time zone",true,"","",null,true],["c","Products",15,"DeletedBy","character varying(64)",true,"","",null,true],["c","Products",16,"DeletedOnUtc","timestamp with time zone",true,"","",null,true],["c","Products",17,"IsDeleted","boolean",false,"","","false",true],["k","Products","PK_Products","p",["Id"],null,true],["i","Products","PK_Products","btree",true,true,[["Id",0,"default"]],null,true],["i","Products","IX_Products_BrandId","btree",false,false,[["BrandId",0,"default"]],null,true],["i","Products","IX_Products_CategoryId","btree",false,false,[["CategoryId",0,"default"]],null,true],["i","Products","IX_Products_IsDeleted","btree",false,false,[["IsDeleted",0,"default"]],null,true],["i","Products","IX_Products_Sku","btree",true,false,[["Sku",0,"default"]],"(\"IsDeleted\" = false)",true],["i","Products","IX_Products_Slug","btree",true,false,[["Slug",0,"default"]],"(\"IsDeleted\" = false)",true]],[["t","Brands",true],["c","Brands",1,"Id","uuid",false,"","",null,true],["c","Brands",2,"Name","character varying(128)",false,"","",null,true],["c","Brands",3,"Slug","character varying(160)",false,"","",null,true],["c","Brands",4,"Description","character varying(1024)",true,"","",null,true],["c","Brands",5,"LogoUrl","character varying(512)",true,"","",null,true],["c","Brands",6,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Brands",7,"UpdatedAtUtc","timestamp with time zone",true,"","",null,true],["c","Brands",8,"DeletedBy","character varying(64)",true,"","",null,true],["c","Brands",9,"DeletedOnUtc","timestamp with time zone",true,"","",null,true],["c","Brands",10,"IsDeleted","boolean",false,"","","false",true],["k","Brands","PK_Brands","p",["Id"],null,true],["i","Brands","PK_Brands","btree",true,true,[["Id",0,"default"]],null,true],["i","Brands","IX_Brands_IsDeleted","btree",false,false,[["IsDeleted",0,"default"]],null,true],["i","Brands","IX_Brands_Slug","btree",true,false,[["Slug",0,"default"]],"(\"IsDeleted\" = false)",true],["t","Categories",true],["c","Categories",1,"Id","uuid",false,"","",null,true],["c","Categories",2,"Name","character varying(128)",false,"","",null,true],["c","Categories",3,"Slug","character varying(160)",false,"","",null,true],["c","Categories",4,"Description","character varying(1024)",true,"","",null,true],["c","Categories",5,"ParentCategoryId","uuid",true,"","",null,true],["c","Categories",6,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Categories",7,"UpdatedAtUtc","timestamp with time zone",true,"","",null,true],["c","Categories",8,"DeletedBy","character varying(64)",true,"","",null,true],["c","Categories",9,"DeletedOnUtc","timestamp with time zone",true,"","",null,true],["c","Categories",10,"IsDeleted","boolean",false,"","","false",true],["k","Categories","PK_Categories","p",["Id"],null,true],["i","Categories","PK_Categories","btree",true,true,[["Id",0,"default"]],null,true],["i","Categories","IX_Categories_IsDeleted","btree",false,false,[["IsDeleted",0,"default"]],null,true],["i","Categories","IX_Categories_ParentCategoryId","btree",false,false,[["ParentCategoryId",0,"default"]],null,true],["i","Categories","IX_Categories_Slug","btree",true,false,[["Slug",0,"default"]],"(\"IsDeleted\" = false)",true],["t","Products",true],["c","Products",1,"Id","uuid",false,"","",null,true],["c","Products",2,"Sku","character varying(64)",false,"","",null,true],["c","Products",3,"Name","character varying(200)",false,"","",null,true],["c","Products",4,"Slug","character varying(220)",false,"","",null,true],["c","Products",5,"Description","character varying(4000)",true,"","",null,true],["c","Products",6,"BrandId","uuid",false,"","",null,true],["c","Products",7,"CategoryId","uuid",false,"","",null,true],["c","Products",8,"PriceAmount","numeric(18,4)",false,"","",null,true],["c","Products",9,"PriceCurrency","character varying(3)",false,"","",null,true],["c","Products",10,"Stock","integer",false,"","",null,true],["c","Products",11,"IsActive","boolean",false,"","",null,true],["c","Products",12,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Products",13,"UpdatedAtUtc","timestamp with time zone",true,"","",null,true],["c","Products",14,"DeletedBy","character varying(64)",true,"","",null,true],["c","Products",15,"DeletedOnUtc","timestamp with time zone",true,"","",null,true],["c","Products",16,"IsDeleted","boolean",false,"","","false",true],["c","Products",17,"ImageUrl","character varying(512)",true,"","",null,true],["k","Products","PK_Products","p",["Id"],null,true],["i","Products","PK_Products","btree",true,true,[["Id",0,"default"]],null,true],["i","Products","IX_Products_BrandId","btree",false,false,[["BrandId",0,"default"]],null,true],["i","Products","IX_Products_CategoryId","btree",false,false,[["CategoryId",0,"default"]],null,true],["i","Products","IX_Products_IsDeleted","btree",false,false,[["IsDeleted",0,"default"]],null,true],["i","Products","IX_Products_Sku","btree",true,false,[["Sku",0,"default"]],"(\"IsDeleted\" = false)",true],["i","Products","IX_Products_Slug","btree",true,false,[["Slug",0,"default"]],"(\"IsDeleted\" = false)",true]],[["t","Brands",true],["c","Brands",1,"Id","uuid",false,"","",null,true],["c","Brands",2,"Name","character varying(128)",false,"","",null,true],["c","Brands",3,"Slug","character varying(160)",false,"","",null,true],["c","Brands",4,"Description","character varying(1024)",true,"","",null,true],["c","Brands",5,"LogoUrl","character varying(512)",true,"","",null,true],["c","Brands",6,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Brands",7,"UpdatedAtUtc","timestamp with time zone",true,"","",null,true],["c","Brands",8,"DeletedBy","character varying(64)",true,"","",null,true],["c","Brands",9,"DeletedOnUtc","timestamp with time zone",true,"","",null,true],["c","Brands",10,"IsDeleted","boolean",false,"","","false",true],["k","Brands","PK_Brands","p",["Id"],null,true],["i","Brands","PK_Brands","btree",true,true,[["Id",0,"default"]],null,true],["i","Brands","IX_Brands_IsDeleted","btree",false,false,[["IsDeleted",0,"default"]],null,true],["i","Brands","IX_Brands_Slug","btree",true,false,[["Slug",0,"default"]],"(\"IsDeleted\" = false)",true],["t","Categories",true],["c","Categories",1,"Id","uuid",false,"","",null,true],["c","Categories",2,"Name","character varying(128)",false,"","",null,true],["c","Categories",3,"Slug","character varying(160)",false,"","",null,true],["c","Categories",4,"Description","character varying(1024)",true,"","",null,true],["c","Categories",5,"ParentCategoryId","uuid",true,"","",null,true],["c","Categories",6,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Categories",7,"UpdatedAtUtc","timestamp with time zone",true,"","",null,true],["c","Categories",8,"DeletedBy","character varying(64)",true,"","",null,true],["c","Categories",9,"DeletedOnUtc","timestamp with time zone",true,"","",null,true],["c","Categories",10,"IsDeleted","boolean",false,"","","false",true],["k","Categories","PK_Categories","p",["Id"],null,true],["i","Categories","PK_Categories","btree",true,true,[["Id",0,"default"]],null,true],["i","Categories","IX_Categories_IsDeleted","btree",false,false,[["IsDeleted",0,"default"]],null,true],["i","Categories","IX_Categories_ParentCategoryId","btree",false,false,[["ParentCategoryId",0,"default"]],null,true],["i","Categories","IX_Categories_Slug","btree",true,false,[["Slug",0,"default"]],"(\"IsDeleted\" = false)",true],["t","Products",true],["c","Products",1,"Id","uuid",false,"","",null,true],["c","Products",2,"Sku","character varying(64)",false,"","",null,true],["c","Products",3,"Name","character varying(200)",false,"","",null,true],["c","Products",4,"Slug","character varying(220)",false,"","",null,true],["c","Products",5,"Description","character varying(4000)",true,"","",null,true],["c","Products",6,"BrandId","uuid",false,"","",null,true],["c","Products",7,"CategoryId","uuid",false,"","",null,true],["c","Products",8,"PriceAmount","numeric(18,4)",false,"","",null,true],["c","Products",9,"PriceCurrency","character varying(3)",false,"","",null,true],["c","Products",10,"Stock","integer",false,"","",null,true],["c","Products",11,"IsActive","boolean",false,"","",null,true],["c","Products",12,"CreatedAtUtc","timestamp with time zone",false,"","",null,true],["c","Products",13,"UpdatedAtUtc","timestamp with time zone",true,"","",null,true],["c","Products",14,"ImageUrl","character varying(512)",true,"","",null,true],["c","Products",15,"DeletedBy","character varying(64)",true,"","",null,true],["c","Products",16,"DeletedOnUtc","timestamp with time zone",true,"","",null,true],["c","Products",17,"IsDeleted","boolean",false,"","","false",true],["k","Products","PK_Products","p",["Id"],null,true],["i","Products","PK_Products","btree",true,true,[["Id",0,"default"]],null,true],["i","Products","IX_Products_BrandId","btree",false,false,[["BrandId",0,"default"]],null,true],["i","Products","IX_Products_CategoryId","btree",false,false,[["CategoryId",0,"default"]],null,true],["i","Products","IX_Products_IsDeleted","btree",false,false,[["IsDeleted",0,"default"]],null,true],["i","Products","IX_Products_Sku","btree",true,false,[["Sku",0,"default"]],"(\"IsDeleted\" = false)",true],["i","Products","IX_Products_Slug","btree",true,false,[["Slug",0,"default"]],"(\"IsDeleted\" = false)",true]]]$gs_expected$::pg_catalog.jsonb) AS candidate(facts)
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
