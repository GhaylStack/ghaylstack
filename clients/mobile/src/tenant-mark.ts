import { tenantLogo } from './resources.ts';

function readField(value: unknown, key: string): unknown {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) {
    return undefined;
  }

  // Only own data properties can come from a parsed JSON object.
  return Object.getOwnPropertyDescriptor(value, key)?.value;
}

function hasControlCharacter(raw: string): boolean {
  // All Unicode controls (C0, DEL and C1) fit in one UTF-16 code unit.
  for (let i = 0; i < raw.length; i++) {
    const code = raw.charCodeAt(i);
    if (code < 0x20 || (code >= 0x7f && code <= 0x9f)) return true;
  }
  return false;
}

export function selectTenantMark(theme: unknown, dark: boolean, origin: string): string | undefined {
  const assets = readField(theme, 'brandAssets');
  const keys = dark ? ['logoDarkUrl', 'logoUrl'] : ['logoUrl'];

  for (const key of keys) {
    const raw = readField(assets, key);
    if (typeof raw !== 'string' || hasControlCharacter(raw)) continue;

    const uri = tenantLogo(raw, origin);
    if (uri) return uri;
  }

  return undefined;
}
