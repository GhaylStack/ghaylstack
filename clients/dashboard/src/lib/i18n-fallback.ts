export function missingKeyFallback(key: string, defaultValue?: string | null) {
  const last = key.split(/[.:]/).pop() ?? "";
  return defaultValue ?? (last.charAt(0).toUpperCase() + last.slice(1));
}
export function fallbackChain(deploymentDefault: string, supported: readonly string[]): string | string[] {
  const preferred = supported.find(tag => tag.toLowerCase() === deploymentDefault.toLowerCase());
  return preferred && preferred !== "en-US" ? [preferred, "en-US"] : "en-US";
}
