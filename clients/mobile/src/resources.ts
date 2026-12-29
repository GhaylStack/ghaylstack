import { apiOrigin } from "./session.ts";

export const guid = /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i;

export function internalDestination(raw?: string | null) {
  const match = /^\/(tickets|chat)\/([^/?#]+)(?:\?messageId=([^/?#]+))?$/.exec(raw ?? "");
  if (!match || !guid.test(match[2]) || (match[3] && !guid.test(match[3]))) return;
  return { name: match[1] === "tickets" ? "ticket" : "conversation", id: match[2] };
}

export function attachmentId(body: string): string | undefined {
  const id = body.startsWith("file-asset:") ? body.slice("file-asset:".length) : "";
  return guid.test(id) ? id : undefined;
}

export function userIds(raw: string): string[] | undefined {
  const ids = raw.split(/[,،]/).map((value) => value.trim().toLowerCase());
  if (!ids.every((id) => guid.test(id))) return;
  return [...new Set(ids)];
}

export function storageAddress(raw: string, origin: string, development: boolean) {
  if (!raw?.trim() || /[\\#\u0000-\u001f]/.test(raw) || /^(?:[\w+.-]+:)?\/\/[^/]*@/i.test(raw)) {
    throw new Error("Invalid file address");
  }
  const url = new URL(raw, origin);
  if (url.username || url.password || (url.protocol !== "https:" && url.protocol !== "http:")) {
    throw new Error("Invalid file address");
  }
  apiOrigin(url.origin, development);
  return url.href;
}

export function tenantLogo(raw: string | null | undefined, origin: string) {
  if (!raw) return;
  try {
    const url = storageAddress(raw, origin, true);
    if (new URL(url).origin === origin) return url;
  } catch {
    // The packaged mark remains available for invalid or absent branding.
  }
}

export function extension(name: string) {
  return /\.([a-z0-9]{1,8})$/i.exec(name)?.[1] ?? "bin";
}

export function uniqueChronological<T extends { id: string; createdAtUtc: string }>(items: T[]) {
  return Array.from(new Map(items.map((item) => [item.id, item])).values()).sort(
    (a, b) => Date.parse(a.createdAtUtc) - Date.parse(b.createdAtUtc),
  );
}

// Keep retry keys outside network helpers. A key belongs to one intent in one
// screen instance and survives an ambiguous response until the write succeeds.
export function writeKeys(create: () => string) {
  const pending = new Map<string, string>();
  return async function attempt<T>(
    method: string,
    path: string,
    data: unknown,
    execute: (key: string) => Promise<T>,
  ): Promise<T> {
    const signature = JSON.stringify([method, path, data]);
    const key = pending.get(signature) ?? create();
    pending.set(signature, key);
    const result = await execute(key);
    pending.delete(signature);
    return result;
  };
}
