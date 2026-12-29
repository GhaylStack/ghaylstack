import { changeLanguage,supportedLanguage } from "@/i18n";
import { tokenStore } from "./token-store";
import { activityStore } from "./inactivity";
export async function installImpersonationFromHash() {
  if (!location.hash.startsWith("#impersonate?")) return;
  const args = new URLSearchParams(location.hash.slice(location.hash.indexOf("?")+1));
  history.replaceState(history.state,"",location.pathname+location.search);
  const token = args.get("token");
  if (!token) return;
  activityStore.set(Date.now());
  tokenStore.beginImpersonation(token,args.get("tenant"));
  const locale = supportedLanguage(args.get("locale"));
  if (locale) await changeLanguage(locale);
}
