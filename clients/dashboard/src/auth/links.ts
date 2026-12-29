import {ApiRequestError} from "@/lib/api-client";
import i18n from "@/i18n";
export function authLink(path:string) {
  const culture = new URLSearchParams(location.search).get("culture");
  return path + (culture ? "?culture="+encodeURIComponent(culture) : "");
}
export function internalPath(value:unknown) {
  return typeof value === "string" && /^\/(?![\\/])/.test(value) && !/[\s\\]/.test(value) ? value : "/";
}
export function authError(error:unknown) {
  if (error instanceof ApiRequestError) {
    const details = [error.problem?.detail,error.problem?.title].find(value=>typeof value === "string" && value.trim());
    if (details) return details;
    if (error.problem?.errors) return error.message;
  }
  return i18n.t("auth:login.errorFallback");
}
