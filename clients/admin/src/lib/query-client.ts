import { QueryClient } from "@tanstack/react-query"
import { tokenStore, currentSession } from "@/auth/token-store"
import { ApiRequestError } from "@/lib/api-client"

export const queryClient = new QueryClient({
  defaultOptions: {
    queries: {
      staleTime: 30000,
      refetchOnWindowFocus: false,
      retry: (count, error) => count < 2 &&
        !(error instanceof ApiRequestError && [401, 403].includes(error.status)) && error.name !== "AbortError",
    },
    mutations: { retry: false },
  },
})

let scope = currentSession()
tokenStore.subscribe(() => {
  const next = currentSession()
  if (next !== scope) {
    scope = next
    queryClient.clear()
  }
})
