import {useTranslation} from "react-i18next";
import {Link} from "react-router-dom";
import {Button} from "./ui/button";
export function RouteError() {
  const {t} = useTranslation();
  return <div className="empty" role="alert"><h1>{t("routeError.title")}</h1>
    <p>{t("routeError.unexpected")}</p>
    <Button onClick={()=>location.reload()}>{t("routeError.reload")}</Button>
    <Link to="/">{t("routeError.goHome")}</Link></div>;
}
