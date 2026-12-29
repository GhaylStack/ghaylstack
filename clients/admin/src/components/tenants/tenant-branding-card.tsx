import { useState } from "react"
import { Palette, RotateCcw, Save, X } from "lucide-react"
import { toast } from "sonner"
import { DEFAULT_DARK_PALETTE, DEFAULT_LIGHT_PALETTE, getTenantTheme, resetTenantTheme, updateTenantTheme,
  type PaletteDto, type TenantThemeDto } from "@/api/tenants"
import { currentSession } from "@/auth/token-store"
import { useGrants } from "@/auth/use-auth"
import { Failure } from "@/components/controls"
import { Read } from "@/components/data"
import { FormActions, SettingsSection } from "@/components/list"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { ConfirmDialog } from "@/components/ui/confirm-dialog"
import { useCommand, useRead } from "@/hooks/operations"
import { isPaletteColor, safeBrandAsset, withBrandUploads, type BrandFiles } from "@/lib/branding-assets"
import { MultitenancyPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

const slots = [
  ["logo", "logoUrl", "deleteLogo"],
  ["logoDark", "logoDarkUrl", "deleteLogoDark"],
  ["favicon", "faviconUrl", "deleteFavicon"],
] as const
const swatches = Object.keys(DEFAULT_LIGHT_PALETTE) as (keyof PaletteDto)[]
const palettes = { lightPalette: DEFAULT_LIGHT_PALETTE, darkPalette: DEFAULT_DARK_PALETTE }

type Props = { tenantId: string, canUpdate: boolean }
export function TenantBrandingCard({ tenantId, canUpdate }: Props) {
  const can = useGrants()
  const text = useLabels("tenants")
  const allowed = can(MultitenancyPermissions.Tenants.ViewTheme)
  const query = useRead("branding", tenantId, () => getTenantTheme(tenantId), { enabled: allowed })
  if (!allowed) return null
  if (query.error) return <Failure error={query.error} retry={() => void query.refetch()} />
  return <Read query={query} loading={text("branding.loading")}>
    {initial => <BrandEditor key={tenantId} tenantId={tenantId} initial={initial}
      canUpdate={canUpdate && can(MultitenancyPermissions.Tenants.UpdateTheme)} />}
  </Read>
}

function contrast(hex: string) {
  if (!isPaletteColor(hex)) return undefined
  const [red, green, blue] = [1, 3, 5].map(start => {
    const channel = Number.parseInt(hex.slice(start, start + 2), 16) / 255
    return channel <= .04045 ? channel / 12.92 : ((channel + .055) / 1.055) ** 2.4
  })
  return red * .2126 + green * .7152 + blue * .0722 > .179 ? "#000" : "#fff"
}

function BrandEditor({ initial, tenantId, canUpdate }: Props & { initial: TenantThemeDto }) {
  const text = useLabels("tenants")
  const common = useLabels()
  const [changes, setChanges] = useState<TenantThemeDto>()
  const theme = changes ?? initial
  const [tab, select] = useState<keyof typeof palettes>("lightPalette")
  const palette = theme[tab]
  const [files, choose] = useState<BrandFiles>({})
  const [fileError, invalid] = useState("")
  const [confirm, setConfirm] = useState(false)
  const assets = theme.brandAssets
  const dirty = Object.values(files).some(Boolean) || (!!changes && JSON.stringify(changes) !== JSON.stringify(initial))
  const valid = [theme.lightPalette, theme.darkPalette].every(item => swatches.every(key => isPaletteColor(item[key]))) &&
    slots.every(([, key]) => !assets[key] || !!safeBrandAsset(assets[key])) && !fileError
  function clear() {
    setChanges(undefined)
    choose({})
    invalid("")
    setConfirm(false)
  }
  const save = useCommand(async () => {
    const session = currentSession()
    const prepared = await withBrandUploads({ ...theme, isDefault: false }, files)
    session.throwIfAborted()
    await updateTenantTheme(tenantId, prepared)
  }, ["branding"], () => {
    clear()
    toast.success(text("branding.toast.saved"))
  })
  const reset = useCommand(() => resetTenantTheme(tenantId), ["branding"], () => {
    clear()
    toast.success(text("branding.toast.reset"))
  })
  const locked = !canUpdate || save.isPending || reset.isPending
  function changeColor(key: keyof PaletteDto, value: string) {
    setChanges({ ...theme, [tab]: { ...palette, [key]: value } })
  }

  return <SettingsSection icon={Palette} title={text("branding.title")} description={text("branding.description")}>
    <div className="inline">
      {initial.isDefault && <Badge>{text("branding.badge.default")}</Badge>}
      {dirty && <Badge variant="warning">{text("branding.badge.unsaved")}</Badge>}
      {(["lightPalette", "darkPalette"] as const).map(key =>
        <Button key={key} variant={tab === key ? "default" : "outline"} aria-pressed={tab === key}
          onClick={() => select(key)}>{text(key === "lightPalette" ? "branding.palette.light" : "branding.palette.dark")}</Button>)}
      {canUpdate && <Button variant="ghost" disabled={locked}
        onClick={() => setChanges({ ...theme, [tab]: { ...palettes[tab] } })}>{text("branding.palette.resetPalette")}</Button>}
    </div>
    <div className="palette">{swatches.map(key => {
      const label = text("branding.paletteField." + key)
      const ok = isPaletteColor(palette[key])
      return <div className="field" key={key}>
        <label htmlFor={"color-" + key}>{label}</label>
        <div className="inline">
          <input type="color" aria-label={text("branding.color.pick", { name: label })}
            value={ok ? palette[key].slice(0, 7) : "#000000"} disabled={locked} onChange={e => changeColor(key, e.target.value)} />
          <input id={"color-" + key} className="grow" dir="ltr" aria-label={text("branding.color.aria", { name: label })}
            aria-invalid={!ok} value={palette[key]} maxLength={9} disabled={locked} onChange={e => changeColor(key, e.target.value)} />
        </div>
      </div>
    })}</div>
    {swatches.every(key => isPaletteColor(palette[key])) && <div className="card" style={{ background: palette.background }}>
      <div className="card stack" style={{ background: palette.surface, color: contrast(palette.surface) }}>
        <h3>{text(tab === "lightPalette" ? "branding.preview.light" : "branding.darkPreview")}</h3>
        <span>{text("branding.preview.paragraph")}</span>
        <div className="inline">
          <span className="button" style={{ background: palette.primary, color: contrast(palette.primary) }}>{text("branding.preview.primaryAction")}</span>
          <span className="badge" style={{ background: palette.secondary, color: contrast(palette.secondary) }}>{text("branding.preview.secondary")}</span>
        </div>
      </div>
    </div>}
    <header><h3>{text("branding.assets.title")}</h3><p>{text("branding.assets.description")}</p></header>
    {slots.map(([slot, field, deletion]) => {
      const url = assets[field] || ""
      const label = text("branding.assets." + field)
      const preview = safeBrandAsset(url)
      return <div className="row" key={slot}>
        {preview && <img alt={label} width={48} height={48} src={preview} referrerPolicy="no-referrer" />}
        <label className="grow field">{label}
          <input dir="ltr" value={url} aria-invalid={!!url && !preview} disabled={locked || !!files[slot]}
            onChange={e => {
              const value = e.target.value
              setChanges({ ...theme, brandAssets: { ...assets, [field]: value || null, [deletion]: !value } })
            }} />
          {url && !preview && <small role="alert">{text("branding.assets.invalidOrigin")}</small>}
        </label>
        {canUpdate && <>
          <label className="grow field">{text("branding.assets.upload", { label })}
            <input type="file" accept=".png,.jpg,.jpeg,.ico" key={files[slot]?.name || "empty"}
              aria-label={text("branding.assets.upload", { label })} disabled={locked}
              onChange={event => {
                const file = event.target.files?.[0]
                if (!file) return
                if (!/\.(png|jpe?g|ico)$/i.test(file.name) || file.size > 5 * 1024 ** 2) {
                  invalid(text("branding.assets.invalidFile"))
                  event.target.value = ""
                  return
                }
                invalid("")
                choose({ ...files, [slot]: file })
                setChanges({ ...theme, brandAssets: { ...assets, [deletion]: false, [field]: null } })
              }} />
            {files[slot] && <small><bdi>{files[slot]?.name}</bdi></small>}
          </label>
          {(url || files[slot]) && <Button variant="outline" size="icon" disabled={locked}
            aria-label={common("imageInput.remove") + " " + label} onClick={() => {
              choose({ ...files, [slot]: undefined })
              invalid("")
              setChanges({ ...theme, brandAssets: { ...assets, [field]: null, [deletion]: true } })
            }}><X size={16} /></Button>}
        </>}
      </div>
    })}
    {fileError && <p role="alert">{fileError}</p>}
    {save.error && <Failure error={save.error} label={text("branding.toast.saveFailed")} />}
    {reset.error && !confirm && <Failure error={reset.error} label={text("branding.toast.resetFailed")} />}
    {canUpdate && <FormActions align="between">
      <Button variant="outline" aria-label={text("branding.resetAria")} disabled={locked}
        onClick={() => initial.isDefault && !initial.hasStoredTheme && !dirty ? reset.mutate() : setConfirm(true)}>
        <RotateCcw size={15} />{text("branding.reset")}
      </Button>
      <Button disabled={locked || !dirty || !valid} onClick={() => save.mutate()}><Save size={15} />
        {text(save.isPending ? "branding.saving" : "branding.save")}
      </Button>
    </FormActions>}
    <ConfirmDialog open={confirm} onOpenChange={setConfirm} title={text("branding.reset")} destructive
      description={reset.error ? <Failure error={reset.error} /> : text("branding.resetAria")}
      confirmLabel={text("branding.reset")} pending={reset.isPending} onConfirm={() => reset.mutate()} />
  </SettingsSection>
}
