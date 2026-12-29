import {Command} from "cmdk";
import {useNavigate} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {useAuth,useAccess} from "@/auth/use-auth";
import {Modal} from "../shared";
import {navigation} from "../layout/nav-data";
import {useTheme} from "../theme/theme-provider";
import {accents} from "../theme/appearance-options";
import {accentName} from "../theme/colors";

export function CommandPaletteDialog({open,onOpenChange}:{open:boolean;onOpenChange:(open:boolean)=>void}) {
  const {t,i18n} = useTranslation("commandPalette");
  const {user} = useAuth();
  const can = useAccess();
  const theme = useTheme();
  const navigate = useNavigate();
  const links = navigation(user?.permissions ?? []);
  const commands:{label:string;group:string;keywords:string;run:()=>void}[] = [];
  function add(group:string,label:string,keyword:string,run:()=>void) {
    const language = i18n.language;
    const name = "keywords."+keyword;
    const text = (i18n.getResource(language,"commandPalette",name) as string|undefined) ?? "";
    commands.push({group,label,keywords:text,run});
  }
  for (const link of links) {
    const key = link.to.split("/").at(-1) || "overview";
    const label = i18n.getResource(i18n.language,"commandPalette","nav."+key+".label") as string|undefined;
    add("navigate",label || t("common:"+link.labelKey),"nav-"+key,()=>void navigate(link.to));
  }
  for (const page of ["profile","security","notifications","keys","appearance"]) {
    add("account",t("account."+page+".label"),"acc-"+page,()=>void navigate("/settings/"+(page==="keys" ? "api-keys":page)));
  }
  const create = [
    ["brand","/catalog/brands","Catalog.Brands.Create"],["category","/catalog/categories","Catalog.Categories.Create"],
    ["product","/catalog/products","Catalog.Products.Create"],["ticket","/tickets","Tickets.Create"],
    ["file","/files","Files.Upload"],["user","/identity/users","Users.Create"],
    ["group","/identity/groups","Groups.Create"],["role","/identity/roles","Roles.Create"],
    ["channel","/chat","Chat.Channels.Create"],
  ];
  for (const [label,url,permission] of create) {
    if(can(permission) && links.some(link=>link.to===url)) {
      add("create",t("create."+label+".label"),"create-"+label,()=>void navigate(url+"?create=1"));
    }
  }
  for(const mode of ["light","dark","system"] as const) add("theme",t("theme."+mode),"theme-"+mode,()=>theme.setMode(mode));
  for(const accent of accents) add("accent",t("accent.set",{name:accentName(accent)}),"accent",()=>theme.setAccent(accent.id));
  add("session",t("session.logout.label"),"sess-logout",()=>window.dispatchEvent(new Event("dashboard:logout")));
  return <Modal open={open} close={()=>onOpenChange(false)} title={t("ui.srTitle")} description={t("ui.srDescription")}>
    <Command loop label={t("ui.srTitle")} filter={(value,search)=>value.toLocaleLowerCase().includes(search.trim().toLocaleLowerCase()) ? 1 : 0}>
      <Command.Input placeholder={t("ui.searchPlaceholder")} aria-label={t("ui.searchAria")} />
      <Command.List>
        <Command.Empty>{t("ui.emptyTitle")}</Command.Empty>
        {Array.from(new Set(commands.map(c=>c.group))).map(group=>
          <Command.Group key={group} heading={t("group."+group)}>
            {commands.filter(item=>item.group===group).map(item=><Command.Item key={item.label} value={item.label+" "+item.keywords}
              onSelect={()=>{onOpenChange(false);item.run();}}>{item.label}</Command.Item>)}
          </Command.Group>)}
      </Command.List>
    </Command>
  </Modal>;
}
