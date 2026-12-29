export function missingKeyFallback(key: string, defaultValue?: string | null) {
  const part = key.split(/[.:]/).at(-1) ?? key
  return defaultValue ?? part.charAt(0).toUpperCase() + part.slice(1)
}

export function fallbackChain(deploymentDefault: string, supported: readonly string[]): string | string[] {
  const preferred = supported.find(locale => locale === deploymentDefault)
  return preferred && preferred !== "en-US" ? [preferred, "en-US"] : "en-US"
}
