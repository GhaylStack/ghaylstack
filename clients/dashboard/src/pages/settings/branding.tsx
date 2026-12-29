import {useState} from "react";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {Paintbrush} from "lucide-react";
import {DEFAULT_DARK_PALETTE,DEFAULT_LIGHT_PALETTE,updateTenantTheme,resetTenantTheme,type PaletteDto,type TenantThemeDto} from "@/api/tenants";
import {useAccess} from "@/auth/use-auth";
import {sessionSignal} from "@/auth/token-store";
import {useTenantTheme} from "@/components/theme/use-tenant-branding";
import {isPaletteColor,withBrandUploads,safeBrandAsset,type BrandFiles,type AssetSlot} from "@/lib/branding-assets";
import {queryClient} from "@/lib/query-client";
import {describe} from "@/lib/list-helpers";
import {useAction} from "@/hooks/data";
import {Busy,Denied,Panel} from "@/components/shared";
import {ErrorBand,EntityPageHeader} from "@/components/list";
import {Button} from "@/components/ui/button";
const slots = ["logo","logoDark","favicon"] as const;
const colorKeys = Object.keys(DEFAULT_LIGHT_PALETTE) as (keyof PaletteDto)[];
const removeFlag = {logo:"deleteLogo",logoDark:"deleteLogoDark",favicon:"deleteFavicon"} as const;

function Colors({value,dark,change}:{value:PaletteDto;dark:boolean;change:(colors:PaletteDto)=>void}) {
  const {t} = useTranslation("settings");
  const defaults = dark ? DEFAULT_DARK_PALETTE:DEFAULT_LIGHT_PALETTE;
  const color = (name:keyof PaletteDto)=>isPaletteColor(value[name]) ? value[name]:defaults[name];
  return <Panel title={t(dark?"branding.darkPalette":"branding.lightPalette")} action={
    <Button variant="ghost" onClick={()=>change({...defaults})}>{t("branding.resetPalette")}</Button>}>
    <div className="shade-preview" style={{backgroundColor:color("background")}}>
      <div className="panel stack" style={{backgroundColor:color("surface"),color:dark ? "#f5f7fd":"#122032"}}>
        <small style={{color:color("secondary")}}>{t(dark?"branding.darkPreview":"branding.lightPreview")}</small>
        <strong>{t("branding.preview.samplePage")}</strong>
        <span>{t("branding.preview.body")}</span>
        <div className="actions">
          <span className="badge" style={{backgroundColor:color("primary"),color:color("surface")}}>{t("branding.preview.primaryAction")}</span>
          <span style={{color:color("success")}}>{t("branding.preview.active")}</span>
          <span style={{color:color("error")}}>{t("branding.preview.error")}</span>
        </div>
      </div>
    </div>
    {colorKeys.map(key=>{
      const label = t("branding.field."+key);
      return <div className="color-field" key={key}>
        <span>{label}</span>
        <input type="color" aria-label={t("branding.pickColor",{label})} value={color(key).slice(0,7).toLowerCase()}
          onChange={e=>change({...value,[key]:e.target.value})}/>
        <input dir="ltr" value={value[key]} required maxLength={9} aria-invalid={!isPaletteColor(value[key])}
          aria-label={t("branding.colorAriaLabel",{label})} onChange={e=>change({...value,[key]:e.target.value})}/>
      </div>;
    })}
  </Panel>;
}
function Editor({initial,queryKey}:{initial:TenantThemeDto;queryKey:readonly unknown[]}) {
  const {t} = useTranslation("settings");
  const [draft,setDraft] = useState(initial);
  const [files,choose] = useState<BrandFiles>({});
  const [revision,advance] = useState(0);
  const action = useAction();
  const valid = [draft.darkPalette,draft.lightPalette].every(palette=>colorKeys.every(key=>isPaletteColor(palette[key]))) &&
    slots.every(key=>!draft.brandAssets[key+"Url" as keyof typeof draft.brandAssets] || safeBrandAsset(draft.brandAssets[`${key}Url`]));
  const dirty = JSON.stringify(initial)!==JSON.stringify(draft) || Object.values(files).some(Boolean);
  function asset(slot:AssetSlot,url:string,file?:File) {
    choose(previous=>({...previous,[slot]:file}));
    setDraft(previous=>({...previous,isDefault:false,brandAssets:{
      ...previous.brandAssets,[slot]:undefined,[slot+"Url"]:url || null,[removeFlag[slot]]:!file && !url,
    }}));
  }
  function submit(reset:boolean) {
    const signal = sessionSignal();
    void action.run(async()=>{
      if(reset) await resetTenantTheme();
      else {
        const payload = await withBrandUploads({...draft,isDefault:false},files);
        signal.throwIfAborted();
        await updateTenantTheme(payload);
      }
      signal.throwIfAborted();
      await queryClient.invalidateQueries({queryKey});
      return queryClient.getQueryData<TenantThemeDto>(queryKey);
    },latest=>{
      if(latest) setDraft(latest);
      choose({});advance(value=>value+1);
      toast.success(t(reset?"branding.toastReset":"branding.toastSaved"));
    },reason=>toast.error(t(reset?"branding.resetFailed":"branding.saveFailed"),{description:describe(reason)}));
  }
  return <>
    <EntityPageHeader icon={Paintbrush} title={t("branding.title")} description={t("branding.description")}>
      {(dirty || draft.isDefault) && <span className="badge">{t(dirty?"branding.badgeUnsaved":"branding.badgeDefault")}</span>}
      <Button variant="outline" aria-label={t("branding.resetAriaLabel")} disabled={action.pending} onClick={()=>submit(true)}>{t("branding.resetToDefaults")}</Button>
      <Button disabled={!valid || !dirty || action.pending} onClick={()=>submit(false)}>{t(action.pending?"branding.saving":"branding.save")}</Button>
    </EntityPageHeader>
    <fieldset className="stack" disabled={action.pending}>
      <div className="columns">{(["lightPalette","darkPalette"] as const).map(field=><Colors key={field} value={draft[field]}
        dark={field==="darkPalette"} change={colors=>setDraft({...draft,isDefault:false,[field]:colors})}/>)}</div>
      <Panel title={t("branding.assets.title")} body={t("branding.assets.description")}>
        {slots.map(key=>{
          const label = t("branding.assets."+key);
          const value = draft.brandAssets[`${key}Url`] ?? "";
          const invalid = !!value && !safeBrandAsset(value);
          return <div className="stack" key={key}>
            <label className="field">{label}<input dir="ltr" value={value} onChange={e=>asset(key,e.target.value)} aria-invalid={invalid}
              placeholder={t("branding.assets.placeholder")}/></label>
            {invalid && <ErrorBand message={t("branding.assets.invalidOrigin")}/>}
            <div className="apart">
              <input key={revision} className="asset-picker" type="file" accept="image/jpeg,image/png,image/x-icon,.ico"
                aria-label={t("branding.assets.upload",{label})} onChange={event=>{
                  const file = event.target.files?.[0];
                  if(!file) return;
                  if(file.size>5*1024**2 || !/\.(jpe?g|png|ico)$/i.test(file.name)) {
                    event.target.value="";toast.error(t("branding.assets.invalidFile"));return;
                  }
                  asset(key,"",file);
                }}/>
              {(value || files[key]) && <Button variant="outline" onClick={()=>{asset(key,"");advance(n=>n+1);}}>{t("common:list.clear")}</Button>}
            </div>
          </div>;
        })}
      </Panel>
    </fieldset>
  </>;
}
export function BrandingSettings() {
  const can = useAccess();
  const {query,queryKey,canView} = useTenantTheme();
  const {t} = useTranslation("settings");
  if(!canView || !can("Tenants.UpdateTheme")) return <Denied/>;
  if(!query.data && query.error) return <ErrorBand message={describe(query.error)}/>;
  if(!query.data) return <Busy text={t("branding.loading")}/>;
  return <Editor initial={query.data} queryKey={queryKey}/>;
}
