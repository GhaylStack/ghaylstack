import { env } from "@/env"

export type HealthStatus = "Healthy" | "Degraded" | "Unhealthy" | string;
export type HealthEntry = {
    name: string;
    status: HealthStatus;
    description?: string | null;
    durationMs: number;
    details?: Record<string, unknown> | null;
};
export type HealthResult = {
    status: HealthStatus;
    results: HealthEntry[];
};

async function probe(path: string): Promise<HealthResult> {
  const response = await fetch(env.apiBase + "/health/" + path, {
    signal: AbortSignal.timeout(8000), cache: "no-store", headers: { Accept: "application/json" },
  })
  if (!response.ok && response.status !== 503) throw new Error("HTTP " + response.status)
  const body = await response.json().catch(() => null)
  return {
    status: typeof body?.status === "string" ? body.status : response.ok ? "Healthy" : "Unhealthy",
    results: Array.isArray(body?.results) ? body.results : [],
  }
}

export const getLiveness = () => probe("live")
export const getReadiness = () => probe("ready")
