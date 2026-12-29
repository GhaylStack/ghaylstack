import { createContext, useContext, useLayoutEffect, useState } from "react"

type Theme = "light" | "dark";
type ThemeContextValue = {
    theme: Theme;
    setTheme: (t: Theme) => void;
    toggle: () => void;
};
const state = createContext<ThemeContextValue | null>(null)
const key = "GhaylStack.admin.theme"

function current(): Theme {
  try {
    const value = localStorage.getItem(key)
    if (value === "light" || value === "dark") return value
  } catch { /* Use the system preference. */ }
  return window.matchMedia?.("(prefers-color-scheme: light)").matches ? "light" : "dark"
}

export function ThemeProvider({ children }: { children: React.ReactNode }) {
  const [theme, select] = useState(current)
  useLayoutEffect(() => {
    document.documentElement.classList.toggle("dark", theme === "dark")
    document.documentElement.style.colorScheme = theme
  }, [theme])
  function setTheme(next: Theme) {
    select(next)
    try { localStorage.setItem(key, next) } catch { /* Keep the current tab working. */ }
  }
  return <state.Provider value={{ theme, setTheme, toggle: () => setTheme(theme === "dark" ? "light" : "dark") }}>
    {children}
  </state.Provider>
}

export function useTheme() {
  const value = useContext(state)
  if (!value) throw new Error("ThemeProvider missing")
  return value
}
