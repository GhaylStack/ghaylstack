import { useState } from "react"
import { Link, useParams } from "react-router-dom"
import { toast } from "sonner"
import { AlertCircle, CheckCircle, Clock } from "lucide-react"
import { changeTenantActivation, getTenantProvisioningStatus, getTenantStatus, retryTenantProvisioning,
  type TenantDto } from "@/api/tenants"
import { useGrants } from "@/auth/use-auth"
import { Facts, Read } from "@/components/data"
import { Failure } from "@/components/controls"
import { ActiveGrantsCard } from "@/components/impersonation/active-grants-card"
import { ImpersonateDialog } from "@/components/impersonation/impersonate-dialog"
import { FormSection, PageHeader } from "@/components/list"
import { AdjustValidityDialog } from "@/components/tenants/adjust-validity-dialog"
import { RenewTenantDialog } from "@/components/tenants/renew-tenant-dialog"
import { TenantBrandingCard } from "@/components/tenants/tenant-branding-card"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { ConfirmDialog } from "@/components/ui/confirm-dialog"
import { useCommand, useRead } from "@/hooks/operations"
import { ApiRequestError } from "@/lib/api-client"
import { formatDate, formatDateTime } from "@/lib/format"
import { IdentityPermissions, MultitenancyPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"
import { useOperatorTerms } from "@/lib/operator-terms"

const { Tenants } = MultitenancyPermissions
function Provisioning({ id }: { id: string }) {
  const can = useGrants()
  const text = useLabels("tenants")
  const term = useOperatorTerms()
  const state = useRead("provisioning", id, () => getTenantProvisioningStatus(id), {
    retry: false,
    refetchInterval: query => {
      const status = query.state.data?.status
      if (query.state.error || status === "Completed" || status === "Failed") return false
      return 2000
    },
  })
  const retry = useCommand(() => retryTenantProvisioning(id), ["provisioning", "tenant", "tenants"],
    () => toast.success(text("detail.toast.reQueued")))
  return <FormSection title={text("detail.provisioning.title")} description={text("detail.provisioning.description")}>
    {state.error instanceof ApiRequestError && state.error.status === 404 ?
      <div><h3>{text("detail.provisioning.notTracked")}</h3><p>{text("detail.provisioning.notTrackedBody")}</p></div> :
      <Read query={state} loading={text("detail.provisioning.loadingBody")}>
        {run => {
          const failed = run.status === "Failed"
          const complete = run.status === "Completed"
          const Icon = failed ? AlertCircle : complete ? CheckCircle : Clock
          const failedStep = run.steps?.find(item => item.status === "Failed")?.step
          return <>
            <div className="inline" aria-live="polite">
              <Badge variant={failed ? "danger" : complete ? "success" : "info"}><Icon size={14} />{term(run.status)}{complete && run.currentStep && " · " + run.currentStep}</Badge>
              {!failed && !complete && <span>{text("detail.provisioning.inFlight")} · {run.currentStep}</span>}
              {failed && <span className="danger">{text("detail.provisioning.failedAt", {
                step: failedStep || run.currentStep || text("detail.provisioning.unknownStep"),
              })}</span>}
              <code dir="ltr">{run.correlationId}</code>
            </div>
            <small>{formatDateTime(run.createdUtc)} · {formatDateTime(run.startedUtc)} → {formatDateTime(run.completedUtc)}</small>
            {run.error && <p role="alert">{run.error}</p>}
            {run.steps?.map(step => <div key={step.step} className="row">
              <div className="grow"><strong>{step.step}</strong><p>{formatDateTime(step.startedUtc)} → {formatDateTime(step.completedUtc)}</p></div>
              <Badge variant={step.status === "Failed" ? "danger" : step.status === "Completed" ? "success" : "info"}>{term(step.status)}</Badge>
              {step.error && <span role="alert">{step.error}</span>}
            </div>)}
            {failed && can(Tenants.Update) &&
              <Button disabled={retry.isPending} onClick={() => retry.mutate()}>{text("detail.provisioning.retry")}</Button>}
            {retry.error && <Failure error={retry.error} label={text("detail.toast.retryFailed")} />}
          </>
        }}
      </Read>}
  </FormSection>
}

function Account({ tenant }: { tenant: TenantDto }) {
  const text = useLabels("tenants")
  const can = useGrants()
  const [action, setAction] = useState<"activate" | "renew" | "adjust" | "impersonate">()
  const { id, name, isActive, validUpto } = tenant
  const change = useCommand(() => changeTenantActivation(id, !isActive), ["tenants", "tenant"], () => {
    toast.success(text(isActive ? "detail.toast.deactivated" : "detail.toast.activated"))
    setAction(undefined)
  })
  const close = () => { setAction(undefined); change.reset() }
  return <>
    <PageHeader crumbs={[]} title={name || text("detail.header.fallbackTitle")} description={text("detail.validUntil", { date: formatDate(validUpto) })}
      badge={<>
        <Badge variant={isActive ? "success" : "muted"}>{text(isActive ? "detail.badge.active" : "detail.badge.inactive")}</Badge>
        {tenant.plan && <Badge variant="info"><bdi>{tenant.plan}</bdi></Badge>}
        {tenant.expiryState === "InGrace" && <Badge variant="warning">{text("detail.expiry.inGrace")}</Badge>}
        {tenant.expiryState === "Expired" && <Badge variant="danger">{text("detail.expiry.expired")}</Badge>}
      </>}
      actions={<>
        {can(Tenants.Update) && <Button variant={isActive ? "destructive" : "default"} onClick={() => setAction("activate")}>
          {text(isActive ? "detail.actions.deactivate" : "detail.actions.activate")}
        </Button>}
        {can(Tenants.UpgradeSubscription) && <>
          <Button variant="outline" title={text("detail.actions.adjustHint")} onClick={() => setAction("adjust")}>{text("detail.actions.adjust")}</Button>
          <Button title={text("detail.actions.renewHint")} onClick={() => setAction("renew")}>{text("detail.actions.renew")}</Button>
        </>}
        {can(IdentityPermissions.Users.Impersonate, IdentityPermissions.Users.View) &&
          <Button variant="outline" onClick={() => setAction("impersonate")}>{text("detail.actions.impersonate")}</Button>}
      </>} />
    <Provisioning id={id} />
    <FormSection title={name || text("detail.details.title")} description={text("detail.details.description")}>
      <Facts rows={[
        [text("detail.row.identifier"), <code>{id}</code>],
        [text("detail.row.adminEmail"), <bdi>{tenant.adminEmail}</bdi>], [text("detail.row.jwtIssuer"), tenant.issuer],
        [text("detail.row.plan"), tenant.plan || text("create.preview.defaultPlan")],
        [text("detail.row.validUntil"), formatDate(validUpto)],
        [text("detail.row.status"), tenant.expiryState === "Expired" ? text("detail.expiry.expired") :
          tenant.expiryState === "InGrace" ? text("detail.expiry.inGrace") + " · " + formatDate(tenant.graceEndsUtc) :
            text(isActive ? "detail.badge.active" : "detail.badge.inactive")],
      ]} />
    </FormSection>
    <ActiveGrantsCard tenantId={id} />
    <TenantBrandingCard tenantId={id} canUpdate={can(Tenants.UpdateTheme)} />
    <ConfirmDialog open={action === "activate" && can(Tenants.Update)} onOpenChange={close} destructive={isActive}
      title={text(isActive ? "detail.confirm.deactivateTitle" : "detail.confirm.activateTitle")}
      description={change.error ? <Failure error={change.error} /> :
        text(isActive ? "detail.confirm.deactivateBody" : "detail.confirm.activateBody", { name })}
      confirmLabel={text(isActive ? "detail.confirm.deactivate" : "detail.confirm.activate")}
      onConfirm={() => change.mutate()} pending={change.isPending} />
    <RenewTenantDialog open={action === "renew"} onOpenChange={close} tenantId={id} currentPlanKey={tenant.plan} validUpto={validUpto} />
    <AdjustValidityDialog open={action === "adjust"} onOpenChange={close} tenantId={id} validUpto={validUpto} />
    <ImpersonateDialog open={action === "impersonate"} onOpenChange={close} tenantId={id} tenantName={name} />
  </>
}

export function TenantDetailPage() {
  const { id = "" } = useParams()
  const text = useLabels("tenants")
  const status = useRead("tenant", id, () => getTenantStatus(id))
  return <>
    <Link to="/tenants">{text("detail.back")}</Link>
    <Read query={status} loading={text("detail.loading")}>{tenant => <Account key={id} tenant={tenant} />}</Read>
  </>
}
