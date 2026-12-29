import {createRoot} from "react-dom/client";
import {loadRuntimeConfig,env} from "./env";
import {initI18n} from "./i18n";
import {installImpersonationFromHash} from "./auth/impersonation-handoff";
import "./styles.css";
async function start(root:HTMLElement) {
  if (!document.querySelector('link[rel="stylesheet"][href="/fonts/fonts.css"]')) {
    const fontSheet = document.createElement("link");
    fontSheet.rel = "stylesheet";
    fontSheet.href = "/fonts/fonts.css";
    document.head.append(fontSheet);
  }
  await loadRuntimeConfig();
  await initI18n(env.defaultLanguage);
  await installImpersonationFromHash();
  const {App} = await import("./App");
  createRoot(root).render(<App/>);
}
const root = document.getElementById("root");
if (root) void start(root).catch(()=>{
  root.setAttribute("role","alert");
  root.textContent = navigator.language.startsWith("ar") ? "تعذّر تحميل لوحة التحكم. أعد تحميل الصفحة." : "Dashboard unavailable. Reload this page.";
});
