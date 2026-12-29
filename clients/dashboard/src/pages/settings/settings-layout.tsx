import type { LucideIcon } from "lucide-react";

import {NavLink,Outlet} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {useAccess} from "@/auth/use-auth";
import {cn} from "@/lib/cn";
export function SettingsLayout(): import("react").JSX.Element {
  const {t} = useTranslation("settings");
  const can = useAccess();
  const tabs = ["profile","security","appearance","notifications","apiKeys"];
  if(can("Tenants.ViewTheme") && can("Tenants.UpdateTheme")) tabs.splice(3,0,"branding");
  return <>
    <h1>{t("title")}</h1>
    <nav className="tabs" aria-label={t("sectionsNav")}>
      {tabs.map(key=><NavLink key={key} title={t("tab."+key+".hint")} to={"/settings/"+(key==="apiKeys"?"api-keys":key)}>
        {t("tab."+key+".label")}</NavLink>)}
    </nav>
    <Outlet/>
  </>;
}

export function SettingsSection({ title, icon: Icon, description, footer, className, children, }: {
    title?: string;
    icon?: LucideIcon;
    description?: React.ReactNode;
    footer?: React.ReactNode;
    className?: string;
    children: React.ReactNode;
}): import("react").JSX.Element {
  return <section className={cn("panel stack",className)}>
    {title && <header className="section-heading"><div><h2>{Icon && <Icon/>}{title}</h2>{description && <p>{description}</p>}</div></header>}
    {children}{footer && <footer>{footer}</footer>}
  </section>;
}
