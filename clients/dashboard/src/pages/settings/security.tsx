import {useState} from "react";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {Laptop,Smartphone} from "lucide-react";
import {changePassword,enrollTwoFactor,verifyEnrollTwoFactor,disableTwoFactor,getMyProfileWithETag,type TwoFactorEnrollmentResponse} from "@/api/identity";
import {getMySessions,revokeSession,revokeAllOtherSessions,type UserSessionDto} from "@/api/sessions";
import {useAccess} from "@/auth/use-auth";
import {strength} from "@/auth/strength";
import {useData,useAction} from "@/hooks/data";
import {formatTimestamp,describe} from "@/lib/list-helpers";
import {latinDigits} from "@/lib/regional";
import {Password} from "@/components/auth/password";
import {Button} from "@/components/ui/button";
import {Badge} from "@/components/ui/badge";
import {ErrorBand} from "@/components/list";
import {Empty,Panel,Modal,Result,Confirm} from "@/components/shared";

function PasswordChange({close}:{close:()=>void}) {
  const {t} = useTranslation("settings");
  const [password,current] = useState("");
  const [newPassword,update] = useState("");
  const [confirmNewPassword,confirm] = useState("");
  const action = useAction();
  const [submitted,validate] = useState(false);
  const problem = newPassword.length<8 ? "security.validation.min8" : newPassword===password ?
    "security.validation.mustDiffer" : confirmNewPassword!==newPassword ? "security.validation.mismatch" : undefined;
  return <Modal open close={close} locked={action.pending} title={t("security.password.change")} description={t("security.password.dialogDescription")}>
    <form className="stack" noValidate onChange={()=>{action.clear();validate(false);}} onSubmit={event=>{
      event.preventDefault();
      validate(true);
      if(password && !problem) void action.run(()=>changePassword({password,newPassword,confirmNewPassword}),()=>{
        toast.success(t("security.password.toastSuccess"),{description:t("security.password.toastSuccessDesc")});close();
      },()=>{});
    }}>
      <Password id="currentPassword" autoComplete="current-password" label={t("security.password.current")} value={password} onChange={e=>current(e.target.value)} required/>
      <Password id="newPassword" autoComplete="new-password" label={t("security.password.new")} value={newPassword} onChange={e=>update(e.target.value)} required minLength={8}/>
      {newPassword && !submitted && <small role="status">{newPassword===password ? t("security.validation.mustDiffer") :
        newPassword.length<8 ? t("security.validation.min8"):t("security.strength."+strength(newPassword))}</small>}
      <Password id="confirmNewPassword" autoComplete="new-password" label={t("security.password.confirm")} value={confirmNewPassword}
        onChange={e=>confirm(e.target.value)} required minLength={8}/>
      {submitted && problem && <ErrorBand message={t(problem)}/>}
      {confirmNewPassword && <small role="status">{t(confirmNewPassword===newPassword?"security.password.match":"security.password.mismatchYet")}</small>}
      {Boolean(action.error) && <ErrorBand message={describe(action.error)}/>}
      <div className="actions end"><Button variant="outline" onClick={close}>{t("security.password.cancel")}</Button>
        <Button type="submit" disabled={!password || !newPassword || !confirmNewPassword || action.pending}>{t(action.pending?"security.password.updating":"security.password.update")}</Button></div>
    </form>
  </Modal>;
}

function TwoFactor({enabled}:{enabled:boolean}) {
  const {t} = useTranslation("settings");
  const [enrollment,begin] = useState<TwoFactorEnrollmentResponse & {qr:string}>();
  const [input,change] = useState("");
  const [password,typePassword] = useState("");
  const action = useAction("profile");
  const start = useAction();
  const code = latinDigits(input).replace(/\s/g,"");
  function close() { begin(undefined);change("");action.clear(); }
  return <Panel title={t("security.twoFa.title")} body={t("security.twoFa.description")} action={
    <Badge variant={enabled?"success":"default"}>{t(enabled?"security.twoFa.badgeOn":"security.twoFa.badgeOff")}</Badge>}>
    {enabled ? <form className="stack" onChange={action.clear} onSubmit={event=>{
      event.preventDefault();
      if (!password || action.pending) return;
      void action.run(async()=>{
        const result = await disableTwoFactor(password);
        if (result?.success===false) throw new Error(t("security.twoFa.disableWrongPassword"));
      },()=>{
        typePassword("");
        toast.success(t("security.twoFa.disabledToast"));
      },()=>{});
    }}>
      <p>{t("security.twoFa.disableDescription")}</p>
      <Password id="disablePassword" label={t("security.password.current")} autoComplete="current-password" required
        value={password} disabled={action.pending} onChange={e=>typePassword(e.target.value)}/>
      {!!action.error && <ErrorBand message={describe(action.error)}/>}
      <div><Button variant="destructive" disabled={!password || action.pending} type="submit">
        {t(action.pending ? "security.twoFa.disabling" : "security.twoFa.disable")}
      </Button></div>
    </form> : <div>
      <Button disabled={start.pending} onClick={()=>void start.run(async()=>{
        const data = await enrollTwoFactor();
        const qr = await import("qrcode").then(module=>module.toDataURL(data.authenticatorUri,{width:240,margin:3})).catch(()=>"");
        return {...data,qr};
      },begin)}>{t(start.pending?"security.twoFa.generating":"security.twoFa.enable")}</Button></div>}
    {!enabled && enrollment && <Modal open locked={action.pending} close={close} title={t("security.twoFa.enable")}
      description={t("security.twoFa.enrollHint")}>
      <form className="stack" onChange={action.clear} onSubmit={event=>{
        event.preventDefault();
        if(!/^\d{6}$/.test(code)) return;
        void action.run(async()=>{
          const result = await verifyEnrollTwoFactor(code);
          if(result?.success===false) throw new Error(t("security.twoFa.verifyMismatch"));
        },()=>{
          toast.success(t("security.twoFa.enabledToast"));close();
        },()=>{});
      }}>
          {enrollment.qr && <img className="qr" src={enrollment.qr} alt={t("security.twoFa.qrAlt")}/>}
          <small>{t("security.twoFa.manualEntry")}</small>
          <div className="apart"><code>{enrollment.sharedKey}</code>
            <Button variant="outline" onClick={()=>void navigator.clipboard.writeText(enrollment.sharedKey)
              .then(()=>toast.success(t("security.twoFa.copied"))).catch(()=>toast.error(t("common:errorBand.failure")))}>{t("security.twoFa.copy")}</Button></div>
          <label className="field">{t("security.twoFa.codeLabel")}<input dir="ltr" autoComplete="one-time-code" inputMode="numeric"
            placeholder={t("security.twoFa.codePlaceholder")} required value={input} onChange={e=>change(e.target.value)}/></label>
        {Boolean(action.error) && <ErrorBand message={describe(action.error)}/>}
        <div className="actions end"><Button variant="outline" onClick={close}>{t("security.twoFa.cancel")}</Button>
          <Button type="submit" disabled={action.pending || !/^\d{6}$/.test(code)}>
            {t("security.twoFa.confirmEnable")}</Button></div>
      </form>
    </Modal>}
  </Panel>;
}
function Sessions({rows}:{rows:UserSessionDto[]}) {
  const {t} = useTranslation("settings");
  const can = useAccess();
  const [remove,select] = useState<UserSessionDto|"all">();
  const action = useAction("sessions");
  const active = rows.filter(row=>row.isActive);
  const current = active.filter(row=>row.isCurrentSession && row.id);
  const all = current.length===1 && active.filter(row=>row.isCurrentSession).length===1 && active.some(row=>!row.isCurrentSession);
  const allowed = can("Sessions.Revoke");
  return <Panel title={t("security.sessions.title")} body={t("security.sessions.description")}
    action={<Badge variant="success">{t("security.sessions.activeCount",{count:active.length})}</Badge>}>
    {!rows.length && <Empty title={t("security.sessions.emptyTitle")} body={t("security.sessions.emptyBody")}/>}
    {[...rows].sort((a,b)=>Number(b.isCurrentSession)-Number(a.isCurrentSession)).map(row=>
      <div className="apart" key={row.id}>
        <div className="row">{/mobile/i.test(row.deviceType ?? "") ? <Smartphone/>:<Laptop/>}
          <div className="vertical"><strong><bdi>{[row.browser || t("security.sessions.unknownBrowser"),row.browserVersion,
            row.operatingSystem || t("security.sessions.unknownOs"),row.osVersion].filter(Boolean).join(" ")}</bdi></strong>
            <small>{t("security.sessions.meta",{ip:row.ipAddress || t("security.sessions.unknownIp"),
              lastActivity:formatTimestamp(row.lastActivityAt),expires:formatTimestamp(row.expiresAt)})}</small></div>
        </div>
        {!row.isActive ? <Badge>{t("security.sessions.revokedBadge")}</Badge> : row.isCurrentSession ?
          <Badge variant="brand">{t("security.sessions.thisDevice")}</Badge> :
          allowed && <Button variant="outline" disabled={action.pending} onClick={()=>select(row)}>{t("security.sessions.revoke")}</Button>}
      </div>)}
    {allowed && <div><Button disabled={!all || action.pending} variant="outline" onClick={()=>select("all")}>{t("security.sessions.signOutOthers")}</Button></div>}
    {remove && allowed && <Confirm close={()=>select(undefined)} pending={action.pending} title={t(remove==="all"?"security.sessions.signOutOthers":"security.sessions.revoke")}
      act={()=>{
        if(remove==="all"){
          if(all) void action.run(()=>revokeAllOtherSessions(current[0].id),result=>{
            select(undefined);toast.success(t("security.sessions.toastRevokedCount",{count:result.revokedCount}));
          });
        } else if(active.some(row=>row.id===remove.id && !row.isCurrentSession)) void action.run(()=>revokeSession(remove.id),()=>{
          select(undefined);toast.success(t("security.sessions.toastRevoked"));
        });
      }}>{remove==="all" ? <p>{t("security.sessions.description")}</p> :
        <bdi>{remove.browser} {remove.ipAddress}</bdi>}</Confirm>}
  </Panel>;
}
export function SecuritySettings(){
  const {t} = useTranslation("settings");
  const can = useAccess();
  const [password,open] = useState(false);
  const profile = useData(["profile"],()=>getMyProfileWithETag());
  const sessions = useData(["sessions","me"],()=>getMySessions(),can("Sessions.View"));
  return <>
    <Panel title={t("security.password.title")} body={t("security.password.description")}>
      <div><Button onClick={()=>open(true)}>{t("security.password.change")}</Button></div>
    </Panel>
    {password && <PasswordChange close={()=>open(false)}/>}
    <Result query={profile}>{data=><TwoFactor enabled={!!data.profile.twoFactorEnabled}/>}</Result>
    {can("Sessions.View") && <Result query={sessions}>{rows=><Sessions rows={rows}/>}</Result>}
  </>;
}
