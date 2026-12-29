import { useState } from "react"
import { Plus, UsersRound } from "lucide-react"
import { listRoles } from "@/api/roles"
import { searchUsers, type SearchUsersParams } from "@/api/users"
import { useGrants } from "@/auth/use-auth"
import { Grid, Pager, Read, RowAction } from "@/components/data"
import { EmptyState } from "@/components/empty-state"
import { EntityPageHeader, FilterBar } from "@/components/list"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { CreateUserDialog } from "@/components/users/create-user-dialog"
import { useRead } from "@/hooks/operations"
import { IdentityPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

export function UsersListPage() {
  const can = useGrants()
  const text = useLabels("users")
  const [create, openCreate] = useState(false)
  const [filters, setFilters] = useState<SearchUsersParams>({})
  function update(values: SearchUsersParams) { setFilters({ ...filters, pageNumber: 1, ...values }) }
  const users = useRead("users", filters, () => searchUsers(filters))
  const viewRoles = can(IdentityPermissions.Roles.View)
  const roles = useRead("roles", "list", listRoles, { enabled: viewRoles })
  const filtered = !!filters.search || filters.isActive != null || filters.emailConfirmed != null || !!filters.roleId
  return <>
    <EntityPageHeader icon={UsersRound} title={text("header.title")} total={users.data?.totalCount} unit="account"
      description={users.data && text("header.count", { count: users.data.totalCount })}>
      {can(IdentityPermissions.Users.Create) && <Button onClick={() => openCreate(true)}><Plus size={16} />{text("newUser")}</Button>}
    </EntityPageHeader>
    <FilterBar>
      <input type="search" aria-label={text("search.aria")} placeholder={text("search.placeholder")} value={filters.search ?? ""}
        onChange={e => update({ search: e.target.value })} />
      {(["isActive", "emailConfirmed"] as const).map(field => <select key={field}
        aria-label={text(field === "isActive" ? "filter.status" : "filter.email")} value={String(filters[field] ?? "")}
        onChange={e => update({ [field]: e.target.value ? e.target.value === "true" : undefined })}>
        <option value="">{text(field === "isActive" ? "filter.status" : "filter.email")} · {text("filter.any")}</option>
        <option value="true">{text(field === "isActive" ? "filter.active" : "filter.confirmed")}</option>
        <option value="false">{text(field === "isActive" ? "filter.disabled" : "filter.pending")}</option>
      </select>)}
      {viewRoles && <select aria-label={text("filter.role")} value={filters.roleId ?? ""} onChange={e => update({ roleId: e.target.value })}>
        <option value="">{text("filter.anyRole")}</option>
        {roles.data?.map(role => <option key={role.id} value={role.id}>{role.name}</option>)}
      </select>}
      {filtered && <Button variant="outline" onClick={() => setFilters({})}>{text("clearFilters")}</Button>}
    </FilterBar>
    <Read query={users} loading={text("loading")} failure={text("loadError")}>
      {page => <>
        <Grid items={page.items} title={text("header.title")} keyOf={item => item.id}
          columns={["col.name", "col.username", "filter.email", "col.status"].map(key => text(key))}
          empty={<EmptyState title={text("empty.title")} description={text(filtered ? "empty.withFilters" : "empty.noData")} />}
          render={item => {
            const name = [item.firstName, item.lastName].filter(Boolean).join(" ") || item.userName || text("unnamed")
            return [
              <RowAction to={"/users/" + encodeURIComponent(item.id)} title={text("openUser", { name })}>{name}</RowAction>,
              item.userName && <bdi dir="ltr">@{item.userName}</bdi>,
              <><bdi>{item.email || text("noEmail")}</bdi><small>{text(item.emailConfirmed ? "badge.emailConfirmed" : "badge.emailPending")}</small></>,
              <Badge variant={item.isActive ? "success" : "muted"}>{text(item.isActive ? "badge.active" : "badge.inactive")}</Badge>,
            ]
          }} />
        <Pager result={page} move={pageNumber => update({ pageNumber })} />
      </>}
    </Read>
    <CreateUserDialog open={create} onOpenChange={openCreate} />
  </>
}
