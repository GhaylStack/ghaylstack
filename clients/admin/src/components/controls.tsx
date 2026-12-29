import { useId, useState, type InputHTMLAttributes, type ReactNode } from "react"
import { Eye, EyeOff, RotateCw, Search } from "lucide-react"
import { useLabels } from "@/lib/text"
import { useOperatorTerms } from "@/lib/operator-terms"
import { ApiRequestError, describeError } from "@/lib/api-client"
import { Button } from "./ui/button"
import { Dialog, DialogBody, DialogContent, DialogDescription, DialogFooter, DialogHeader, DialogTitle } from "./ui/dialog"
import { Field, ErrorBand } from "./list"

type EntryProps = InputHTMLAttributes<HTMLInputElement> & {
  label: string, hint?: ReactNode, error?: string, leading?: ReactNode, action?: ReactNode,
}

export function Entry({ id, label, hint, error, type, leading, action, ...props }: EntryProps) {
  const auto = useId()
  const identifier = id ?? auto
  const [shown, reveal] = useState(false)
  const text = useLabels("auth")
  const secret = type === "password"
  return <Field id={identifier} label={label} hint={hint} error={error}>
    <div className="control-wrap" data-leading={!!leading || type === "search"} data-trailing={secret || !!action}>
      {leading ?? (type === "search" && <Search size={16} />)}
      <input type={secret && shown ? "text" : type} id={identifier} aria-invalid={error ? true : undefined}
        aria-describedby={error ? identifier + "-error" : hint ? identifier + "-hint" : undefined} {...props} />
      {secret && <Button variant="ghost" size="icon-sm" aria-pressed={shown}
        aria-label={text(shown ? "login.hidePassword" : "login.showPassword")} onClick={() => reveal(!shown)}>
        {shown ? <EyeOff size={17} /> : <Eye size={17} />}
      </Button>}
      {action}
    </div>
  </Field>
}

export type DialogState = { open: boolean, onOpenChange: (open: boolean) => void }
type FormModal = DialogState & {
  title: string, description?: ReactNode, children: ReactNode, action: string, onSubmit: () => void,
  pending?: boolean, disabled?: boolean, invalid?: boolean, error?: unknown, danger?: boolean, size?: "sm" | "md" | "lg" | "xl",
}
export function Editor({ open, onOpenChange, title, description, children, action, onSubmit,
  pending, disabled, invalid, error, danger, size }: FormModal) {
  const text = useLabels()
  return <Dialog open={open} onOpenChange={pending ? undefined : onOpenChange}>
    <DialogContent size={size} showClose={!pending}>
      <form onSubmit={event => {
        event.preventDefault()
        if (pending || disabled) return
        if (invalid) {
          event.currentTarget.querySelector<HTMLElement>('[aria-invalid="true"]')?.focus()
          return
        }
        onSubmit()
      }}>
        <DialogHeader><DialogTitle>{title}</DialogTitle>
          <DialogDescription asChild><div>{description ?? title}</div></DialogDescription>
        </DialogHeader>
        <DialogBody>
          <fieldset disabled={pending} className="stack">{children}</fieldset>
          {!!error && <Failure error={error} />}
        </DialogBody>
        <DialogFooter>
          <Button variant="outline" disabled={pending} onClick={() => onOpenChange(false)}>{text("actions.cancel")}</Button>
          <Button type="submit" variant={danger ? "destructive" : "default"} disabled={pending || disabled}>
            {pending ? text("confirm.working") : action}
          </Button>
        </DialogFooter>
      </form>
    </DialogContent>
  </Dialog>
}

export function Failure({ error, label, retry }: { error: unknown, label?: string, retry?: () => void }) {
  const term = useOperatorTerms()
  const detail = error instanceof ApiRequestError && error.problem ? describeError(error) : undefined
  return <div className="stack">
    <ErrorBand message={detail || label || describeError(error)} />
    {retry && <Button variant="outline" onClick={retry}><RotateCw size={15} />{term("retry")}</Button>}
  </div>
}
