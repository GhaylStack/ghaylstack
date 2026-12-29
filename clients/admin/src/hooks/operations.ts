import { useMutation, useQuery, useQueryClient, type UseQueryOptions } from "@tanstack/react-query"
import { useAuth } from "@/auth/use-auth"
import { currentSession } from "@/auth/token-store"

type ReadOptions<T> = Pick<UseQueryOptions<T>, "enabled" | "retry" | "refetchInterval" | "staleTime">

export function useRead<T>(topic: string, filters: unknown, load: (signal: AbortSignal) => Promise<T>, options?: ReadOptions<T>) {
  const { user } = useAuth()
  return useQuery<T>({
    queryKey: [topic, user?.tenant, user?.id, filters],
    queryFn: ({ signal }) => load(signal),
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
