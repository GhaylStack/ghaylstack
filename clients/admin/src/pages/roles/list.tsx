import { useState } from "react"
import { Plus, ShieldCheck } from "lucide-react"
import { listRoles } from "@/api/roles"
import { useGrants } from "@/auth/use-auth"
import { Badge } from "@/components/ui/badge"
import { Grid, Read, RowAction } from "@/components/data"
import { EntityPageHeader, FilterBar } from "@/components/list"
import { EmptyState } from "@/components/empty-state"
import { CreateRoleDialog } from "@/components/roles/create-role-dialog"
import { Button } from "@/components/ui/button"
import { useRead } from "@/hooks/operations"
import { IdentityPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

export function RolesListPage() {
  const text = useLabels("roles")
  const can = useGrants()
  const [create, open] = useState(false)
  const [search, setSearch] = useState("")
  const roles = useRead("roles", "list", listRoles)
  const term = search.trim().toLowerCase()
  return <>
    <EntityPageHeader icon={ShieldCheck} title={text("header.title")} description={text("header.description")}
      total={roles.data?.length} unit="role">
      {can(IdentityPermissions.Roles.Create) && <Button onClick={() => open(true)}><Plus size={16} />{text("newRole")}</Button>}
    </EntityPageHeader>
    <FilterBar>
      <input type="search" aria-label={text("search.aria")} placeholder={text("search.placeholder")}
        value={search} onChange={e => setSearch(e.target.value)} />
      {search && <Button variant="outline" onClick={() => setSearch("")}>{text("clearSearch")}</Button>}
    </FilterBar>
    <Read query={roles} loading={text("loading")} failure={text("loadError")}>
      {items => <Grid title={text("header.title")} keyOf={role => role.id}
        items={items.filter(role => (role.name + " " + (role.description ?? "")).toLowerCase().includes(term))}
        columns={["name", "description", "permissions"].map(name => text("col." + name))}
        empty={<EmptyState title={text(term ? "empty.searchTitle" : "empty.title")}
          description={text(term ? "empty.searchDesc" : "empty.description", { term: search })} />}
        render={role => [
          <RowAction title={text("openRole", { name: role.name })} to={"/roles/" + encodeURIComponent(role.id)} className="inline">
            {role.name}
            {["admin", "basic"].includes(role.name.trim().toLowerCase()) && <Badge variant="info">{text("system")}</Badge>}
          </RowAction>,
          role.description || text("noDescription"), role.permissions && text("permCount", { count: role.permissions.length }),
        ]} />}
    </Read>
    <CreateRoleDialog open={create} onOpenChange={open} />
  </>
}
