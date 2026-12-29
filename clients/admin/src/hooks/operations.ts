import { useMutation, useQuery, useQueryClient, type UseQueryOptions } from "@tanstack/react-query"
import { useAuth } from "@/auth/use-auth"
import { useOperatorTerms } from "@/lib/operator-terms"
import { currentSession } from "@/auth/token-store"

type ReadOptions<T> = Pick<UseQueryOptions<T>, "enabled" | "retry" | "refetchInterval" | "staleTime">

export function useRead<T>(topic: string, filters: unknown, load: (signal: AbortSignal) => Promise<T>, options?: ReadOptions<T>) {
  const { user } = useAuth()
  const term = useOperatorTerms()
  return useQuery<T>({
    queryKey: [topic, user?.tenant, user?.id, filters],
    queryFn: async ({ signal }) => {
      const data = await load(signal)
      // GET readers expect an explicit result. Only commands accept an
      // empty body. Optional resources return null when absent.
      if (data === undefined) throw new Error(term("missingResponse"))
      return data
    },
    ...options,
    enabled: !!user && options?.enabled !== false,
  })
}

export function useCommand<T, Input = void>(
  execute: (input: Input) => Promise<T>, affected: string[] = [], done?: (result: T) => void,
) {
  const client = useQueryClient()
  const session = currentSession()
  return useMutation({
    mutationFn: async (input: Input) => {
      session.throwIfAborted()
      const result = await execute(input)
      session.throwIfAborted()
      return result
    },
    onSuccess(result) {
      if (session.aborted) return
      for (const topic of affected) void client.invalidateQueries({ queryKey: [topic] })
      done?.(result)
    },
    retry: false,
    gcTime: 0,
  })
}
