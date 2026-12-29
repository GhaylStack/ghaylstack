import type { ReactNode } from "react"
import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "./dialog"
import { Button } from "./button"
import { useLabels } from "@/lib/text"

type Props = {
  open: boolean, onOpenChange: (open: boolean) => void, title: string, description: ReactNode,
  confirmLabel?: string, cancelLabel?: string, onConfirm: () => void, destructive?: boolean, pending?: boolean,
}

export function ConfirmDialog({ open, onOpenChange, title, description, confirmLabel, cancelLabel,
  onConfirm, destructive, pending }: Props) {
  const text = useLabels()
  return <Dialog open={open} onOpenChange={pending ? undefined : onOpenChange}>
    <DialogContent size="sm">
      <DialogHeader>
        <DialogTitle>{title}</DialogTitle>
        <DialogDescription asChild><div>{description}</div></DialogDescription>
      </DialogHeader>
      <DialogFooter>
        <Button variant="outline" onClick={() => onOpenChange(false)} disabled={pending}>{cancelLabel ?? text("actions.cancel")}</Button>
        <Button variant={destructive ? "destructive" : "default"} disabled={pending} onClick={onConfirm}>
          {pending ? text("confirm.working") : confirmLabel ?? text("confirm.confirm")}
        </Button>
      </DialogFooter>
    </DialogContent>
  </Dialog>
}
