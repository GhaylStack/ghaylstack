import { apiFetch } from "@/lib/api-client"

export function segment(value: string) {
  if (!value || value === "." || value === "..") throw new TypeError("Invalid identifier")
  return encodeURIComponent(value)
}

export function search(path: string, fields: Record<string, unknown>) {
  const query = new URLSearchParams()
  for (const [key, value] of Object.entries(fields)) {
    if (value !== null && value !== undefined && value !== "") query.set(key, String(value))
  }
  return query.size ? path + "?" + query : path
}

export function post<T>(path: string, body: unknown = {}, init?: Parameters<typeof apiFetch>[1]) {
  return apiFetch<T>(path, { ...init, method: "POST", body: JSON.stringify(body) })
}
