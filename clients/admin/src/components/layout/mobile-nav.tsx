import { createContext, useContext, useState, type ReactNode } from "react"
import { Menu } from "lucide-react"
import { Sheet, SheetContent, DialogTitle, DialogDescription } from "@/components/ui/dialog"
import { Button } from "@/components/ui/button"
import { BrandMark } from "@/components/brand-mark"
import { cn } from "@/lib/cn"
import { useLabels } from "@/lib/text"
import { Navigation } from "./sidebar"

type MobileNavContextValue = {
    open: boolean;
    setOpen: (next: boolean) => void;
};
const drawer = createContext<MobileNavContextValue | null>(null)

export function useMobileNav() {
  const value = useContext(drawer)
  if (!value) throw new Error("MobileNavProvider missing")
  return value
}

export function MobileNavProvider({ children }: { children: ReactNode }) {
  const [open, setOpen] = useState(false)
  return <drawer.Provider value={{ open, setOpen }}>{children}</drawer.Provider>
}

export function MobileNavRoot() {
  const text = useLabels()
  const { open, setOpen } = useMobileNav()
  return <Sheet open={open} onOpenChange={setOpen}>
    <SheetContent side="start" className="mobile-rail">
      <DialogTitle className="sr-only">{text("shell.primaryNav")}</DialogTitle>
      <BrandMark />
      <DialogDescription className="sr-only">{text("shell.mobileNavDescription")}</DialogDescription>
      <Navigation collapsed={false} onNavigate={() => setOpen(false)} />
    </SheetContent>
  </Sheet>
}

export function MobileNavTrigger({ className }: { className?: string }) {
  const text = useLabels()
  const { open, setOpen } = useMobileNav()
  return <Button variant="ghost" size="icon" className={cn("drawer-button", className)}
    onClick={() => setOpen(true)} aria-label={text("shell.openNavMenu")} aria-expanded={open}>
    <Menu size={20} />
  </Button>
}

export { MobileNavTrigger as MobileNav }
