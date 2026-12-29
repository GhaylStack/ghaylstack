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
  const valid = password && newPassword.length>=8 && newPassword!==password && confirmNewPassword===newPassword;
  return <Modal open close={close} locked={action.pending} title={t("security.password.change")} description={t("security.password.dialogDescription")}>
    <form className="stack" onChange={action.clear} onSubmit={event=>{
      event.preventDefault();
      if(valid) void action.run(()=>changePassword({password,newPassword,confirmNewPassword}),()=>{
        toast.success(t("security.password.toastSuccess"),{description:t("security.password.toastSuccessDesc")});close();
      },()=>{});
    }}>
      <Password id="currentPassword" autoComplete="current-password" label={t("security.password.current")} value={password} onChange={e=>current(e.target.value)} required/>
      <Password id="newPassword" autoComplete="new-password" label={t("security.password.new")} value={newPassword} onChange={e=>update(e.target.value)} required minLength={8}/>
      {newPassword && <small role="status">{newPassword===password ? t("security.validation.mustDiffer") :
        newPassword.length<8 ? t("security.validation.min8"):t("security.strength."+strength(newPassword))}</small>}
      <Password id="confirmNewPassword" autoComplete="new-password" label={t("security.password.confirm")} value={confirmNewPassword}
        onChange={e=>confirm(e.target.value)} required minLength={8}/>
      {confirmNewPassword && <small role="status">{t(confirmNewPassword===newPassword?"security.password.match":"security.password.mismatchYet")}</small>}
      {Boolean(action.error) && <ErrorBand message={describe(action.error)}/>}
      <div className="actions end"><Button variant="outline" onClick={close}>{t("security.password.cancel")}</Button>
        <Button type="submit" disabled={!valid || action.pending}>{t(action.pending?"security.password.updating":"security.password.update")}</Button></div>
    </form>
  </Modal>;
}

function TwoFactor({enabled}:{enabled:boolean}) {
  const {t} = useTranslation("settings");
  const [enrollment,begin] = useState<TwoFactorEnrollmentResponse & {qr:string}>();
  const [confirm,open] = useState(false);
  const [input,change] = useState("");
  const action = useAction("profile");
  const start = useAction();
  const code = latinDigits(input).replace(/\s/g,"");
  function close() { begin(undefined);open(false);change("");action.clear(); }
  return <Panel title={t("security.twoFa.title")} body={t("security.twoFa.description")} action={
    <Badge variant={enabled?"success":"default"}>{t(enabled?"security.twoFa.badgeOn":"security.twoFa.badgeOff")}</Badge>}>
    <div>{enabled ? <Button variant="outline" onClick={()=>open(true)}>{t("security.twoFa.disable")}</Button> :
      <Button disabled={start.pending} onClick={()=>void start.run(async()=>{
        const data = await enrollTwoFactor();
        const qr = await import("qrcode").then(module=>module.toDataURL(data.authenticatorUri,{width:240,margin:3})).catch(()=>"");
        return {...data,qr};
      },begin)}>{t(start.pending?"security.twoFa.generating":"security.twoFa.enable")}</Button>}</div>
    {(confirm || enrollment) && <Modal open locked={action.pending} close={close} title={t(confirm?"security.twoFa.disable":"security.twoFa.enable")}
      description={t(confirm?"security.twoFa.disableDescription":"security.twoFa.enrollHint")}>
      <form className="stack" onChange={action.clear} onSubmit={event=>{
        event.preventDefault();
        if(confirm ? !input:code.length<6) return;
        void action.run(async()=>{
          const result = await (confirm ? disableTwoFactor(input) : verifyEnrollTwoFactor(code));
          if(result?.success===false) throw new Error(t(confirm?"security.twoFa.disableWrongPassword":"security.twoFa.verifyMismatch"));
        },()=>{
          toast.success(t(confirm?"security.twoFa.disabledToast":"security.twoFa.enabledToast"));close();
        },()=>{});
      }}>
        {enrollment && <>
          {enrollment.qr && <img className="qr" src={enrollment.qr} alt={t("security.twoFa.qrAlt")}/>}
          <small>{t("security.twoFa.manualEntry")}</small>
          <div className="apart"><code>{enrollment.sharedKey}</code>
            <Button variant="outline" onClick={()=>void navigator.clipboard.writeText(enrollment.sharedKey)
              .then(()=>toast.success(t("security.twoFa.copied"))).catch(()=>toast.error(t("common:errorBand.failure")))}>{t("security.twoFa.copy")}</Button></div>
          <label className="field">{t("security.twoFa.codeLabel")}<input dir="ltr" autoComplete="one-time-code" inputMode="numeric"
            placeholder={t("security.twoFa.codePlaceholder")} required value={input} onChange={e=>change(e.target.value)}/></label>
        </>}
        {confirm && <Password id="disablePassword" label={t("security.password.current")} autoComplete="current-password" required
          value={input} onChange={e=>change(e.target.value)}/>}
        {Boolean(action.error) && <ErrorBand message={describe(action.error)}/>}
        <div className="actions end"><Button variant="outline" onClick={close}>{t("security.twoFa.cancel")}</Button>
          <Button type="submit" disabled={action.pending || (confirm ? !input:code.length<6)}>
            {t(confirm?"security.twoFa.disable":"security.twoFa.confirmEnable")}</Button></div>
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
    {remove && <Confirm close={()=>select(undefined)} pending={action.pending} title={t(remove==="all"?"security.sessions.signOutOthers":"security.sessions.revoke")}
      act={()=>{
        if(remove==="all"){
          if(all) void action.run(()=>revokeAllOtherSessions(current[0].id),result=>{
            select(undefined);toast.success(t("security.sessions.toastRevokedCount",{count:result.revokedCount}));
          });
        } else if(active.some(row=>row.id===remove.id && !row.isCurrentSession)) void action.run(()=>revokeSession(remove.id),()=>{
          select(undefined);toast.success(t("security.sessions.toastRevoked"));
        });
      }}>{remove!=="all" && <bdi>{remove.browser} {remove.ipAddress}</bdi>}</Confirm>}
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
