import { useEffect, useState } from "react"
import { Dialog, DialogContent, DialogDescription, DialogHeader, DialogTitle } from "@/components/ui/dialog"
import { Button } from "@/components/ui/button"
import type { DialogState } from "@/components/controls"
import { useLabels } from "@/lib/text"

export type DemoAccount = {
  email: string, password: string, tenant: string, label: string, initials: string, persona: string,
}

export function DemoAccountsDialog({ open, onOpenChange, onPick }: DialogState & { onPick: (entry: DemoAccount) => void }) {
  const text = useLabels("auth")
  const [available, setAvailable] = useState<DemoAccount[]>([])
  useEffect(() => {
    if (!import.meta.env.DEV || !open) return
    const data = import.meta.glob<{ ADMIN_DEMO_ACCOUNTS: DemoAccount[] }>("../../pages/login.demo-accounts.ts")
    let ended = false
    const load = Object.values(data)[0]
    if (load) void load().then(value => { if (!ended) setAvailable(value.ADMIN_DEMO_ACCOUNTS) })
    return () => { ended = true }
  }, [open])
  return <Dialog open={open} onOpenChange={onOpenChange}>
    <DialogContent showClose>
      <DialogHeader>
        <DialogTitle>{text("demo.dialogTitle")}</DialogTitle>
        <DialogDescription>{text("demo.dialogDescription")}</DialogDescription>
      </DialogHeader>
      <div className="stack">
        {available.map(item => <Button variant="outline" key={item.email + item.tenant} onClick={() => onPick(item)}>
          <strong>{item.label}</strong><bdi>{item.email}</bdi>
        </Button>)}
        <small>{text("demo.notVisibleInProduction")}</small>
      </div>
    </DialogContent>
  </Dialog>
}
