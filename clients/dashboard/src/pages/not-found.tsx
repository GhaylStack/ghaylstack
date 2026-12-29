import {useTranslation} from "react-i18next";
import {Link,useLocation} from "react-router-dom";
import {AuthShell} from "@/components/auth/auth-shell";
export function NotFoundPage() {
  const {t} = useTranslation();
  const {pathname} = useLocation();
  return <AuthShell><h1>{t("notFound.title")}</h1>
    <p>{t("notFound.body")}</p><small>{t("notFound.requested")} <bdi>{pathname}</bdi></small>
    <Link to="/">{t("notFound.backHome")}</Link></AuthShell>;
}
