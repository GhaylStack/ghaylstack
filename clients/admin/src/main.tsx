import { createRoot } from "react-dom/client"
import { loadRuntimeConfig, env } from "@/env"
import { initI18n } from "@/i18n"
import common from "./locales/en-US/common.json"
import "@/styles/globals.css"

const target = document.getElementById("root")
if (!target) throw new Error("Application mount unavailable")
const root = createRoot(target)

async function launch() {
  try {
    await loadRuntimeConfig()
    await initI18n(env.defaultLanguage)
    const { App } = await import("@/App")
    root.render(<App />)
  } catch {
    root.render(<main className="ghayl-auth-shell">
      <section className="ghayl-auth-card auth-column" role="alert">
        <h1>{common["routeError.unexpected"]}</h1>
        <button className="button primary" type="button" onClick={() => location.reload()}>{common["routeError.reload"]}</button>
      </section>
    </main>)
  }
}

void launch()
