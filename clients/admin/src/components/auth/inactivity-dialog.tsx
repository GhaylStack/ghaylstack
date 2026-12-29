import { Dialog, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "@/components/ui/dialog"
import { Button } from "@/components/ui/button"
import { useLabels } from "@/lib/text"

type Props = { open: boolean, secondsLeft: number, totalSeconds: number, onStay: () => void, onSignOut: () => void }
export function InactivityDialog({ open, secondsLeft, totalSeconds, onStay, onSignOut }: Props) {
  const text = useLabels("auth")
  return <Dialog open={open}>
    <DialogContent size="sm" onEscapeKeyDown={e => e.preventDefault()} onInteractOutside={e => e.preventDefault()}>
      <DialogHeader>
        <DialogTitle>{text("inactivity.title")}</DialogTitle>
        <DialogDescription>{text("inactivity.description")}</DialogDescription>
      </DialogHeader>
      <div className="stack">
        <strong role="timer">{secondsLeft} {text("inactivity.seconds")}</strong>
        <progress value={secondsLeft} max={totalSeconds} aria-label={text("inactivity.seconds")} />
      </div>
      <DialogFooter>
        <Button onClick={onStay}>{text("inactivity.stay")}</Button>
        <Button variant="outline" onClick={onSignOut}>{text("inactivity.signOutNow")}</Button>
      </DialogFooter>
    </DialogContent>
  </Dialog>
}
