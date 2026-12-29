import { useState } from "react"
import { KeyRound, ShieldCheck, Copy } from "lucide-react"
import { toast } from "sonner"
import { changePassword, getMyProfile } from "@/api/users"
import { disableTwoFactor, enrollTwoFactor, verifyEnrollTwoFactor } from "@/api/two-factor"
import { Editor, Entry, Failure } from "@/components/controls"
import { Read } from "@/components/data"
import { SettingsSection } from "@/components/list"
import { Badge } from "@/components/ui/badge"
import { Button } from "@/components/ui/button"
import { useCommand, useRead } from "@/hooks/operations"
import { latinDigits } from "@/lib/regional"
import { useLabels } from "@/lib/text"

function ChangeSecret({ close }: { close: () => void }) {
  const text = useLabels("settings")
  const [password, setPassword] = useState("")
  const [next, setNext] = useState("")
  const [confirm, setConfirm] = useState("")
  const mismatch = !!confirm && next !== confirm
  const reused = !!password && next === password
  const save = useCommand(() => changePassword({ password, newPassword: next, confirmNewPassword: confirm }), [], () => {
    toast.success(text("security.password.toastSuccess"), { description: text("security.password.toastSuccessDesc") })
    close()
  })

  return <Editor open onOpenChange={close} title={text("security.password.dialogTitle")}
    description={text("security.password.dialogDescription")} action={text("security.password.update")}
    pending={save.isPending} error={save.error} onSubmit={() => save.mutate()}
    disabled={!password || next.length < 8 || next !== confirm || reused}>
    <Entry type="password" required label={text("security.password.current")} autoComplete="current-password"
      value={password} onChange={e => setPassword(e.target.value)} />
    <Entry type="password" required label={text("security.password.new")} autoComplete="new-password"
      hint={text("security.password.newHint")} minLength={8} value={next} onChange={e => setNext(e.target.value)}
      error={reused ? text("security.validation.mustDiffer") : undefined} />
    <Entry type="password" required label={text("security.password.confirm")} autoComplete="new-password"
      value={confirm} onChange={e => setConfirm(e.target.value)} error={mismatch ? text("security.validation.mismatch") : undefined} />
  </Editor>
}

function TwoFactor({ enabled }: { enabled: boolean }) {
  const text = useLabels("settings")
  const [code, setCode] = useState("")
  const [password, setPassword] = useState("")
  const [disable, promptDisable] = useState(false)
  const [confirmed, setConfirmed] = useState(enabled)
  const enroll = useCommand(async () => {
    const data = await enrollTwoFactor()
    const renderer = await import("qrcode")
    const image = await renderer.toDataURL(data.authenticatorUri, { width: 250, margin: 2 }).catch(() => undefined)
    return { image, key: data.sharedKey }
  })
  const change = useCommand(async () => {
    const result = disable ? await disableTwoFactor(password) : await verifyEnrollTwoFactor(code)
    if (!result.success) throw new Error(text(disable ? "security.twoFa.disableFailedDesc" : "security.twoFa.verifyFailedDesc"))
    return !disable
  }, ["profile"], active => {
    setConfirmed(active)
    toast.success(text(active ? "security.twoFa.enabledToast" : "security.twoFa.disabledToast"))
    clear()
  })

  function clear() {
    setPassword("")
    setCode("")
    promptDisable(false)
    change.reset()
    enroll.reset()
  }

  return <SettingsSection icon={ShieldCheck} title={text("security.twoFa.title")}
    description={text(confirmed ? "security.twoFa.disableDescription" : "security.twoFa.enrollDescription")}>
    <div className="inline">
      <Badge variant={confirmed ? "success" : "muted"}>{text(confirmed ? "security.twoFa.badgeEnabled" : "security.twoFa.badgeOff")}</Badge>
      <Button variant="outline" onClick={() => confirmed ? promptDisable(true) : enroll.mutate()} disabled={enroll.isPending}>
        {text(confirmed ? "security.twoFa.disable" : enroll.isPending ? "security.twoFa.generating" : "security.twoFa.enable")}
      </Button>
    </div>
    {enroll.error && <Failure error={enroll.error} label={text("security.twoFa.enrollFailed")} />}
    <Editor open={disable || !!enroll.data} onOpenChange={clear} danger={disable} pending={change.isPending} error={change.error}
      title={text(disable ? "security.twoFa.disable" : "security.twoFa.enable")}
      description={text(disable ? "security.twoFa.disableDescription" : "security.twoFa.enrollHint")}
      action={text(disable ? "security.twoFa.disableShort" : "security.twoFa.confirmEnable")}
      disabled={disable ? !password : code.length !== 6} onSubmit={() => change.mutate()}>
      {disable ? <Entry type="password" required value={password} onChange={e => setPassword(e.target.value)}
        autoComplete="current-password" label={text("security.twoFa.currentPassword")} /> : enroll.data && <>
        {enroll.data.image && <img className="qrcode" src={enroll.data.image} alt={text("security.twoFa.qrAlt")} />}
        <small>{text("security.twoFa.cantScan")}</small>
        <div className="inline">
          <code dir="ltr">{enroll.data.key}</code>
          <Button size="sm" variant="outline" onClick={() => {
            void navigator.clipboard?.writeText(enroll.data.key).then(() => toast.success(text("security.twoFa.copied")))
          }}><Copy size={14} />{text("security.twoFa.copy")}</Button>
        </div>
        <Entry label={text("security.twoFa.codeLabel")} inputMode="numeric" value={code} required dir="ltr"
          autoComplete="one-time-code" placeholder={text("security.twoFa.codePlaceholder")}
          onChange={e => setCode(latinDigits(e.target.value).replace(/\D/g, "").slice(0, 6))} />
      </>}
    </Editor>
  </SettingsSection>
}

export function SecuritySettings() {
  const text = useLabels("settings")
  const profile = useRead("profile", "me", getMyProfile)
  const [open, setOpen] = useState(false)
  return <>
    <SettingsSection title={text("security.password.title")} icon={KeyRound}
      description={text("security.password.description")} footer={<small>{text("security.password.note")}</small>}>
      <Button onClick={() => setOpen(true)}>{text("security.password.change")}</Button>
    </SettingsSection>
    {open && <ChangeSecret close={() => setOpen(false)} />}
    <Read query={profile} loading={text("security.loading")} failure={text("security.loadError")}>
      {user => <TwoFactor key={String(user.twoFactorEnabled)} enabled={!!user.twoFactorEnabled} />}
    </Read>
  </>
}
