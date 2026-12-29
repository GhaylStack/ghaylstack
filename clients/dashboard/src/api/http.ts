import {apiFetch} from "@/lib/api-client";
export function id(value:string) {
  if (!value || value === "." || value === "..") throw new TypeError("Invalid identifier");
  return encodeURIComponent(value);
}
export function params(values:object = {}, capital = false) {
  const query = new URLSearchParams();
  for (const [key,value] of Object.entries(values)) {
    if (value == null || value === "") continue;
    query.set(capital ? key.charAt(0).toUpperCase()+key.slice(1) : key, String(value));
  }
  return query.size ? "?"+query.toString() : "";
}
export type Options = Parameters<typeof apiFetch>[1];
export const get = apiFetch;
export function send<T>(method:string,path:string,body?:object,options?:Options) {
  return apiFetch<T>(path,{...options,method,body:body && JSON.stringify(body)});
}
export function arrayOf<T>(value:T[]|{items:T[]}):T[] {
  return Array.isArray(value) ? value : value?.items ?? [];
}
