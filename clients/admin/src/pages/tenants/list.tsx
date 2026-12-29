import { useState } from "react"
import { Building2, Plus } from "lucide-react"
import { listTenants } from "@/api/tenants"
import { useGrants } from "@/auth/use-auth"
import { Grid, Pager, Read, RowAction } from "@/components/data"
import { EmptyState } from "@/components/empty-state"
import { EntityPageHeader } from "@/components/list"
import { CreateTenantDialog } from "@/components/tenants/create-tenant-dialog"
import { Button } from "@/components/ui/button"
import { Badge } from "@/components/ui/badge"
import { useRead } from "@/hooks/operations"
import { formatDate } from "@/lib/format"
import { MultitenancyPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

export function TenantsListPage() {
  const can = useGrants()
  const text = useLabels("tenants")
  const [pageNumber, setPage] = useState(1)
  const [open, create] = useState(false)
  const tenants = useRead("tenants", { pageNumber }, () => listTenants({ pageNumber }))
  return <>
    <EntityPageHeader icon={Building2} title={text("list.header.title")} unit="tenant" total={tenants.data?.totalCount}
      description={tenants.data && text("list.header.count", { count: tenants.data.totalCount })}>
      {can(MultitenancyPermissions.Tenants.Create) && <Button onClick={() => create(true)}>
        <Plus size={16} />{text("list.newTenant")}
      </Button>}
    </EntityPageHeader>
    <Read query={tenants} loading={text("list.loading")} failure={text("list.loadError")}>
      {page => <>
        <Grid items={page.items} keyOf={tenant => tenant.id} title={text("list.header.title")}
          columns={["list.col.tenant", "detail.row.identifier", "detail.row.plan", "list.col.status"].map(key => text(key))}
          empty={<EmptyState title={text("list.empty.title")} description={text("list.empty.description")} />}
          render={tenant => [
            <RowAction title={text("list.openTenant", { name: tenant.name })}
              to={"/tenants/" + encodeURIComponent(tenant.id)}>
              <strong>{tenant.name}</strong><br /><small><bdi>{tenant.adminEmail}</bdi></small>
            </RowAction>,
            <small>{text("list.row.idValid", { id: tenant.id, date: formatDate(tenant.validUpto) })}</small>,
            tenant.plan || text("create.preview.defaultPlan"),
            <div className="inline">
              <Badge variant={tenant.isActive ? "success" : "muted"}>{text(tenant.isActive ? "list.status.active" : "list.status.inactive")}</Badge>
              {tenant.expiryState === "Expired" && <Badge variant="danger">{text("detail.expiry.expired")}</Badge>}
              {tenant.expiryState === "InGrace" && <Badge variant="warning">{text("detail.expiry.inGrace")} · {formatDate(tenant.graceEndsUtc)}</Badge>}
            </div>,
          ]} />
        <Pager result={page} move={setPage} />
      </>}
    </Read>
    <CreateTenantDialog open={open} onOpenChange={create} />
  </>
}
