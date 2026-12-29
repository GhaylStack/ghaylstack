export type HealthStatus = "Healthy" | "Degraded" | "Unhealthy";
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
export type HealthSnapshot = HealthResult & {
    fetchedAt: string;
    roundTripMs: number;
    httpStatus: number;
};

import {env} from "@/env";
import {activeLanguage} from "@/i18n";
import {ApiRequestError, boundedRequest} from "@/lib/api-client";
export async function getReadiness(signal?:AbortSignal):Promise<HealthSnapshot> {
  const request = boundedRequest([signal],8000);
  const start = performance.now();
  try {
    const response = await fetch(env.apiBase+"/health/ready",{
      credentials:"omit",signal:request.signal,cache:"no-store",
      headers:{Accept:"application/json","Accept-Language":activeLanguage()},
    });
    const httpStatus = response.status;
    if (httpStatus !== 200 && httpStatus !== 503) throw new ApiRequestError(httpStatus,String(httpStatus));
    const raw = await response.text();
    let body:Partial<HealthResult> = {};
    if (raw.trim().startsWith("{")) body = JSON.parse(raw);
    return {
      httpStatus, fetchedAt:new Date().toISOString(), roundTripMs:Math.round(performance.now()-start),
      status:body.status ?? (httpStatus === 200 ? "Healthy" : "Unhealthy"),
      results:Array.isArray(body.results) ? body.results : [],
    };
  } finally { request.stop(); }
}
