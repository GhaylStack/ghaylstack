import { DirectionProvider } from "@radix-ui/react-direction"
import { QueryClientProvider } from "@tanstack/react-query"
import { useTranslation } from "react-i18next"
import { RouterProvider } from "react-router-dom"
import { Toaster } from "sonner"
import { AuthProvider } from "@/auth/auth-context"
import { ThemeProvider, useTheme } from "@/components/theme/theme-provider"
import { queryClient } from "@/lib/query-client"
import { router } from "@/routes"

function Console() {
  const { i18n } = useTranslation()
  const { theme } = useTheme()
  return <DirectionProvider dir={i18n.dir()}>
    <AuthProvider>
      <RouterProvider router={router} />
      <Toaster dir={i18n.dir()} theme={theme} position={i18n.dir() === "rtl" ? "bottom-left" : "bottom-right"} />
    </AuthProvider>
  </DirectionProvider>
}

export function App() {
  return <QueryClientProvider client={queryClient}>
    <ThemeProvider><Console /></ThemeProvider>
  </QueryClientProvider>
}
