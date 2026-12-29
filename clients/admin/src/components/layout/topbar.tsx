import { useEffect, useRef, useState } from "react"
import { useQueryClient } from "@tanstack/react-query"
import { Check, Languages, LogOut, Moon, Settings, Sun, User } from "lucide-react"
import { toast } from "sonner"
import { useAuth } from "@/auth/use-auth"
import { currentSession } from "@/auth/token-store"
import { getMyProfile, updateMyProfile } from "@/api/users"
import { useRead } from "@/hooks/operations"
import { refreshAccessToken } from "@/lib/api-client"
import { useRealtime } from "@/realtime/realtime-context"
import { useOperatorTerms } from "@/lib/operator-terms"
import i18n, { changeLanguage } from "@/i18n"
import { useLabels } from "@/lib/text"
import { Button } from "@/components/ui/button"
import { Avatar } from "@/components/ui/avatar"
import { ConfirmDialog } from "@/components/ui/confirm-dialog"
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuLabel,
  DropdownMenuLinkItem, DropdownMenuSeparator, DropdownMenuTrigger } from "@/components/ui/dropdown-menu"
import { useTheme } from "@/components/theme/theme-provider"
import { NotificationBell } from "@/components/notifications/notification-bell"
import { MobileNavTrigger } from "./mobile-nav"

function useLanguageChoice() {
  const text = useLabels()
  const cache = useQueryClient()
  const timer = useRef<number | undefined>(undefined)
  const turn = useRef(0)
  useEffect(() => () => { window.clearTimeout(timer.current) }, [])

  async function select(locale: string) {
    const session = currentSession()
    const sequence = ++turn.current
    window.clearTimeout(timer.current)
    const ok = await changeLanguage(locale)
    if (sequence !== turn.current || session.aborted) return
    if (!ok) {
      toast.error(text("language.loadFailed"), { description: text("language.loadFailedDetail") })
      return
    }
    const address = new URL(location.href)
    if (address.searchParams.has("culture")) {
      address.searchParams.set("culture", locale)
      history.replaceState(history.state, "", address)
    }
    timer.current = window.setTimeout(async () => {
      if (session.aborted) return
      try {
        await updateMyProfile({ locale })
        if (session.aborted || sequence !== turn.current) return
        void cache.invalidateQueries({ queryKey: ["profile"] })
        await refreshAccessToken().catch(() => undefined)
      } catch {
        if (!session.aborted && sequence === turn.current) {
          toast.error(i18n.t("language.saveFailed"), { description: i18n.t("language.saveFailedDetail") })
        }
      }
    }, 300)
  }

  return select
}

function LanguageOptions({ select, inline = false }: { select: (locale: string) => Promise<void>, inline?: boolean }) {
  const text = useLabels()
  return <>
    <DropdownMenuLabel className="menu-label">{text("language")}</DropdownMenuLabel>
    {(["ar-OM", "en-US"] as const).map(locale => {
      const active = i18n.resolvedLanguage === locale
      return <DropdownMenuItem key={locale} aria-current={active} onSelect={event => {
        if (inline) event.preventDefault()
        void select(locale)
      }}>
        {active ? <Check size={16} aria-hidden /> : <Languages size={16} aria-hidden />}
        <span lang={locale}>{text(locale === "ar-OM" ? "language.arOM" : "language.enUS")}</span>
      </DropdownMenuItem>
    })}
  </>
}

export function Topbar() {
  const text = useLabels()
  const { status } = useRealtime()
  const selectLanguage = useLanguageChoice()
  const term = useOperatorTerms()
  const { user, logout } = useAuth()
  const profile = useRead("profile", "me", getMyProfile)
  const { theme, toggle } = useTheme()
  const [confirm, setConfirm] = useState(false)
  const name = user?.name || user?.email || text("shell.unknownUser")
  return <header className="topbar">
    <MobileNavTrigger />
    <div className="scope">
      <span data-connection={status} className="connection" role="status" title={term(status)} aria-label={term(status)} />
      <span>{text("shell.appSubtitle")}</span><bdi>{user?.tenant}</bdi>
    </div>
    <div className="grow" />
    <NotificationBell />
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" size="icon" aria-label={text("language")} title={text("language")}><Languages size={18} /></Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end"><LanguageOptions select={selectLanguage} /></DropdownMenuContent>
    </DropdownMenu>
    <Button variant="ghost" size="icon" onClick={toggle} aria-label={text("theme.title")} title={text("theme.title")}>
      {theme === "dark" ? <Sun size={18} /> : <Moon size={18} />}
    </Button>
    <DropdownMenu>
      <DropdownMenuTrigger asChild>
        <Button variant="ghost" className="profile-trigger" aria-label={text("shell.openProfileMenu")}>
          <Avatar name={name} src={profile.data?.imageUrl} size="sm" /><span>{name}</span>
        </Button>
      </DropdownMenuTrigger>
      <DropdownMenuContent align="end">
        <DropdownMenuLabel className="menu-label">{name}<small><bdi>{user?.email}</bdi></small></DropdownMenuLabel>
        <DropdownMenuLinkItem href="/settings/profile"><User size={16} />{text("account.profile")}</DropdownMenuLinkItem>
        <DropdownMenuLinkItem href="/settings"><Settings size={16} />{text("account.settings")}</DropdownMenuLinkItem>
        <DropdownMenuSeparator />
        <LanguageOptions inline select={selectLanguage} />
        <DropdownMenuSeparator />
        <DropdownMenuItem destructive onSelect={() => setConfirm(true)}><LogOut size={16} />{text("actions.signOut")}</DropdownMenuItem>
      </DropdownMenuContent>
    </DropdownMenu>
    <ConfirmDialog open={confirm} onOpenChange={setConfirm} destructive onConfirm={logout}
      title={text("signOut.title")} description={text("signOut.description")} confirmLabel={text("actions.signOut")} />
  </header>
}
