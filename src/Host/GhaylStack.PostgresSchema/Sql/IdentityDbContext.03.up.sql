CREATE TABLE "identity"."Groups" (
    "Id" pg_catalog.uuid NOT NULL,
    "Name" pg_catalog.varchar(256) NOT NULL,
    "Description" pg_catalog.varchar(1024),
    "IsDefault" pg_catalog.bool NOT NULL,
    "IsSystemGroup" pg_catalog.bool NOT NULL,
    "CreatedAt" pg_catalog.timestamptz DEFAULT CURRENT_TIMESTAMP NOT NULL,
    "CreatedBy" pg_catalog.varchar(450),
    "ModifiedAt" pg_catalog.timestamptz,
    "ModifiedBy" pg_catalog.varchar(450),
    "IsDeleted" pg_catalog.bool NOT NULL,
    "DeletedOnUtc" pg_catalog.timestamptz,
    "DeletedBy" pg_catalog.varchar(450),
    "TenantId" pg_catalog.text NOT NULL,
    CONSTRAINT "PK_Groups" PRIMARY KEY ("Id")
);

CREATE TABLE "identity"."GroupRoles" (
    "GroupId" pg_catalog.uuid NOT NULL,
    "RoleId" pg_catalog.varchar(450) NOT NULL,
    "TenantId" pg_catalog.text NOT NULL,
    CONSTRAINT "PK_GroupRoles" PRIMARY KEY ("GroupId", "RoleId"),
    CONSTRAINT "FK_GroupRoles_Groups_GroupId" FOREIGN KEY ("GroupId") REFERENCES "identity"."Groups" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_GroupRoles_Roles_RoleId" FOREIGN KEY ("RoleId") REFERENCES "identity"."Roles" ("Id") ON DELETE CASCADE
);

CREATE TABLE "identity"."UserGroups" (
    "UserId" pg_catalog.varchar(450) NOT NULL,
    "GroupId" pg_catalog.uuid NOT NULL,
    "AddedAt" pg_catalog.timestamptz DEFAULT CURRENT_TIMESTAMP NOT NULL,
    "AddedBy" pg_catalog.varchar(450),
    "TenantId" pg_catalog.text NOT NULL,
    CONSTRAINT "PK_UserGroups" PRIMARY KEY ("UserId", "GroupId"),
    CONSTRAINT "FK_UserGroups_Groups_GroupId" FOREIGN KEY ("GroupId") REFERENCES "identity"."Groups" ("Id") ON DELETE CASCADE,
    CONSTRAINT "FK_UserGroups_Users_UserId" FOREIGN KEY ("UserId") REFERENCES "identity"."Users" ("Id") ON DELETE CASCADE
);

CREATE INDEX "IX_GroupRoles_GroupId" ON "identity"."GroupRoles" USING btree ("GroupId");

CREATE INDEX "IX_GroupRoles_RoleId" ON "identity"."GroupRoles" USING btree ("RoleId");

CREATE INDEX "IX_Groups_IsDefault" ON "identity"."Groups" USING btree ("IsDefault");

CREATE INDEX "IX_Groups_IsDeleted" ON "identity"."Groups" USING btree ("IsDeleted");

CREATE INDEX "IX_Groups_Name" ON "identity"."Groups" USING btree ("Name");

CREATE INDEX "IX_UserGroups_GroupId" ON "identity"."UserGroups" USING btree ("GroupId");

CREATE INDEX "IX_UserGroups_UserId" ON "identity"."UserGroups" USING btree ("UserId");
