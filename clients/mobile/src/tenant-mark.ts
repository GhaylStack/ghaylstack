import { tenantLogo } from './resources.ts';

function readField(value: unknown, key: string): unknown {
  if (typeof value !== 'object' || value === null || Array.isArray(value)) {
    return undefined;
  }

  // Only own data properties can come from a parsed JSON object.
  return Object.getOwnPropertyDescriptor(value, key)?.value;
}

export function selectTenantMark(theme: unknown, dark: boolean, origin: string): string | undefined {
  const assets = readField(theme, 'brandAssets');
  const keys = dark ? ['logoDarkUrl', 'logoUrl'] : ['logoUrl'];

  for (const key of keys) {
    const raw = readField(assets, key);
    if (typeof raw !== 'string') continue;

    const uri = tenantLogo(raw, origin);
    if (uri) return uri;
  }

  return undefined;
}
