import { Moon, Sun, Check } from "lucide-react"
import { useTheme } from "@/components/theme/theme-provider"
import { SettingsSection } from "@/components/list"
import { useLabels } from "@/lib/text"

export function AppearanceSettings() {
  const text = useLabels("settings")
  const { theme, setTheme } = useTheme()
  return <SettingsSection title={text("appearance.theme.title")} description={text("tab.appearance.hint")}>
    <div className="tiles">
      {(["light", "dark"] as const).map(choice =>
        <button key={choice} type="button" className="card interactive stack" aria-pressed={theme === choice}
          aria-label={text("appearance.theme." + choice)} onClick={() => setTheme(choice)}>
          <span className="inline">{choice === "dark" ? <Moon size={18} /> : <Sun size={18} />}
            <strong>{text("appearance.theme." + choice)}</strong>
            {theme === choice && <span className="inline success"><Check size={15} />{text("appearance.active")}</span>}
          </span>
          <span className="muted">{text("appearance.theme." + choice + "Blurb")}</span>
        </button>)}
    </div>
  </SettingsSection>
}
