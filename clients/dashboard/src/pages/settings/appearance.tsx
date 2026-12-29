import {useState,useEffect} from "react";
import {useTranslation} from "react-i18next";
import {Check,Moon,Sun,Monitor} from "lucide-react";
import {useTheme} from "@/components/theme/theme-provider";
import {fonts,accents,ensureLazyFontsLoaded,buildCustomBrandStops,type CustomAccentSpec} from "@/components/theme/appearance-options";
import {accentName} from "@/components/theme/colors";
import {Button} from "@/components/ui/button";
import {Switch} from "@/components/ui/switch";
import {Panel,Modal} from "@/components/shared";

function Custom({close}:{close:()=>void}) {
  const {t} = useTranslation("settings");
  const theme = useTheme();
  const [draft,setDraft] = useState<CustomAccentSpec>(theme.customAccent);
  const stops = buildCustomBrandStops(draft);
  return <Modal open title={t("appearance.custom.dialogTitle")} close={close} description={t("appearance.custom.dialogDescription")}>
    <label className="field">{t("appearance.custom.hue")}
      <input className="hue" type="range" min={0} max={359} value={draft.h} onChange={e=>setDraft({...draft,h:e.target.valueAsNumber})}/>
    </label>
    <label className="field">{t("appearance.custom.saturation")}
      <input type="range" min={40} max={140} value={Math.round(draft.c*100)} onChange={e=>setDraft({...draft,c:e.target.valueAsNumber/100})}/>
    </label>
    <div className="apart"><strong>{t("appearance.custom.brandLadder")}</strong>
      <small>{t("appearance.custom.spec",{hue:draft.h,chroma:Math.round(draft.c*100)})}</small></div>
    <div className="swatch-line">{stops.map(stop=><span key={stop.var} style={{backgroundColor:stop.value}}/>)}</div>
    <div className="actions end"><Button variant="outline" onClick={close}>{t("appearance.custom.cancel")}</Button>
      <Button onClick={()=>{theme.setCustomAccent(draft);theme.setAccent("custom");close();}}>{t("appearance.custom.apply")}</Button></div>
  </Modal>;
}
export function AppearanceSettings(){
  const {t} = useTranslation("settings");
  const theme = useTheme();
  const [custom,edit] = useState(false);
  useEffect(()=>{ensureLazyFontsLoaded();},[]);
  return <>
    <Panel title={t("appearance.theme.title")} body={t("appearance.theme.description")}>
      <div className="tiles">
        {(["system","light","dark"] as const).map(mode=>{
          const Icon = mode==="system"?Monitor:mode==="dark"?Moon:Sun;
          const label = t("appearance.theme."+mode);
          return <button type="button" className="choice" key={mode} aria-pressed={theme.mode===mode} aria-label={t("appearance.theme.ariaLabel",{label})}
            onClick={()=>theme.setMode(mode)}><Icon/><strong>{label}</strong><small>{t("appearance.theme."+mode+"Blurb")}</small></button>;
        })}
      </div>
    </Panel>
    <Panel title={t("appearance.accent.title")} body={t("appearance.accent.description")}>
      <div className="actions">{accents.map(item=>{
        const active = theme.accent===item.id;
        return <button key={item.id} type="button" className="choice" aria-pressed={active}
          aria-label={item.id==="custom" ? t("appearance.custom.ariaLabel"):t("appearance.accent.ariaLabel",{label:accentName(item)})}
          onClick={()=>item.id==="custom" ? edit(true) : theme.setAccent(item.id)}>
          <span className="swatch" style={{backgroundColor:item.id==="custom" ? buildCustomBrandStops(theme.customAccent)[5].value:item.swatch}}/>
          {accentName(item)}{active && <Check/>}</button>;
      })}</div>
      {custom && <Custom close={()=>edit(false)}/>}
    </Panel>
    <Panel title={t("appearance.font.title")} body={t("appearance.font.description")}>
      <div className="tiles">{fonts.map(font=><button className="choice" type="button" key={font.id}
        aria-pressed={theme.font===font.id} aria-label={t("appearance.font.ariaLabel",{label:font.label})} onClick={()=>theme.setFont(font.id)}>
        <strong dir="ltr" style={{fontFamily:font.family}}>{t("appearance.font.sample")}{" · "}{font.label}</strong>
        {theme.font===font.id && <Check/>}</button>)}</div>
    </Panel>
    <Panel title={t("appearance.density.title")} body={t("appearance.density.description")}>
      <div className="apart"><span>{t("appearance.density.toggle")}</span>
        <Switch checked={theme.density==="compact"} aria-label={t("appearance.density.ariaLabel")}
          onCheckedChange={on=>theme.setDensity(on?"compact":"comfortable")}/></div>
    </Panel>
    <Panel title={t("appearance.motion.title")}>
      <div className="apart"><span>{t("appearance.motion.toggle")}</span>
        <Switch checked={theme.reducedMotion} onCheckedChange={theme.setReducedMotion} aria-label={t("appearance.motion.ariaLabel")}/></div>
    </Panel>
  </>;
}
