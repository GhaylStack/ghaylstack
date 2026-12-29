import { useTranslation } from "react-i18next"
import type { Catalogs } from "@/i18n"

type Options = { count?: number, defaultValue?: string, [variable: string]: unknown }
export type Label = (key: string, variables?: Options) => string

// Record-driven fields and status tables select keys at runtime.
export function useLabels(namespace: keyof Catalogs = "common"): Label {
  const { t } = useTranslation(namespace)
  return t as unknown as Label
}
