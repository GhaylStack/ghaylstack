import { forwardRef, useRef, type HTMLAttributes } from "react"
import * as Modal from "@radix-ui/react-dialog"
import { X } from "lucide-react"
import { cn } from "@/lib/cn"
import { useLabels } from "@/lib/text"

type PhysicalSheetSide = "left" | "right" | "top" | "bottom";
type SheetSide = PhysicalSheetSide | "start" | "end";

export const Dialog = Modal.Root
export const DialogTrigger = Modal.Trigger
export const DialogPortal = Modal.Portal
export const DialogClose = Modal.Close
export const Sheet = Dialog
export const SheetTrigger = DialogTrigger
export const SheetClose = DialogClose

export const DialogOverlay = forwardRef<HTMLDivElement, Modal.DialogOverlayProps>(
  function DialogOverlay({ className, ...props }, ref) {
    return <Modal.Overlay {...props} ref={ref} className={cn("overlay", className)} />
  },
)

type PanelProps = Modal.DialogContentProps & { showClose?: boolean }

const Panel = forwardRef<HTMLDivElement, PanelProps>(
  function Panel({ children, showClose, onOpenAutoFocus, onCloseAutoFocus, ...props }, ref) {
    const text = useLabels()
    const anchor = useRef<HTMLElement | null>(null)
    return <DialogPortal>
      <DialogOverlay />
      <Modal.Content {...props} ref={ref} dir={document.documentElement.dir}
        onOpenAutoFocus={event => {
          anchor.current = document.activeElement instanceof HTMLElement ? document.activeElement : null
          onOpenAutoFocus?.(event)
        }}
        onCloseAutoFocus={event => {
          onCloseAutoFocus?.(event)
          if (!event.defaultPrevented && anchor.current?.isConnected) anchor.current.focus()
        }}>
        {children}
        {showClose && <DialogClose className="panel-close" aria-label={text("dialog.close")}><X size={17} /></DialogClose>}
      </Modal.Content>
    </DialogPortal>
  },
)

export const DialogContent = forwardRef<HTMLDivElement, PanelProps & { size?: "sm" | "md" | "lg" | "xl" }>(
  function DialogContent({ size = "md", className, ...props }, ref) {
    return <Panel {...props} ref={ref} data-size={size} className={cn("panel modal", className)} />
  },
)
export const SheetContent = forwardRef<HTMLDivElement, PanelProps & { side?: SheetSide }>(
  function SheetContent({ side = "end", showClose = true, className, ...props }, ref) {
    return <Panel {...props} showClose={showClose} ref={ref} data-side={side} className={cn("panel sheet", className)} />
  },
)

function container(name: string) {
  return function Container({ className, ...props }: HTMLAttributes<HTMLDivElement>) {
    return <div className={cn(name, className)} {...props} />
  }
}
export const DialogBody = container("panel-body")
export const DialogHeader = container("panel-head")
export const DialogFooter = container("panel-foot")
export const DialogTitle = Modal.Title
export const DialogDescription = Modal.Description
