import {useState} from "react";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {getMyProfileWithETag,updateMyProfile,setProfileImage} from "@/api/identity";
import {useAuth,useAccess} from "@/auth/use-auth";
import {useData,useAction} from "@/hooks/data";
import {ApiRequestError} from "@/lib/api-client";
import {normalizePhone,phonePlaceholder,validPhone} from "@/lib/regional";
import {describe} from "@/lib/list-helpers";
import {ImageInput} from "@/components/file/image-input";
import {Avatar} from "@/components/ui/avatar";
import {Button} from "@/components/ui/button";
import {ErrorBand} from "@/components/list";
import {Panel,Busy} from "@/components/shared";

import {type Version,fields,preserveEdits} from "./profile-draft";
function ProfileEditor({initial}:{initial:Version}) {
  const {t} = useTranslation("settings");
  const can = useAccess();
  const [source,setSource] = useState(initial);
  const [draft,setDraft] = useState(()=>fields(initial));
  const [conflict,warn] = useState(false);
  const [blocked,block] = useState(false);
  const action = useAction("profile");
  const revision = useAction();
  const {profile,etag} = source;
  const original = fields(source);
  const changed = JSON.stringify(draft)!==JSON.stringify(original);
  const [observed,remember] = useState(initial);
  if(initial!==observed) {
    remember(initial);
    if(!changed && !action.pending && !blocked) {
      setSource(initial);
      setDraft(fields(initial));
    }
  }
  const valid = draft.phone===original.phone || validPhone(draft.phone);
  const ready = !blocked && changed && valid && !action.pending;
  function acceptVersion(next:Version) {
    setDraft(current=>preserveEdits(original,current,next));
    setSource(next);block(false);
  }
  function reloadVersion() {
    block(true);
    void revision.run(getMyProfileWithETag,acceptVersion,()=>toast.error(t("profile.loadError")));
  }
  function save() {
    if(!ready) return;
    void action.run(async()=>{
      await updateMyProfile({
        profile,expectedETag:etag,
        firstName:draft.firstName===original.firstName ? profile.firstName ?? null : draft.firstName,
        lastName:draft.lastName===original.lastName ? profile.lastName ?? null : draft.lastName,
        phoneNumber:draft.phone===original.phone ? profile.phoneNumber ?? null : normalizePhone(draft.phone) ?? null,
        locale:profile.locale ?? null,
      });
      return getMyProfileWithETag();
    },result=>{
      setSource(result);setDraft(fields(result));warn(false);toast.success(t("profile.toastSaved"));
    },error=>{
      if (error instanceof ApiRequestError && error.status===412) {
        warn(true);
        reloadVersion();
      } else toast.error(t("profile.toastSaveFail"),{description:describe(error)});
    });
  }
  function image(next:string) {
    if (action.pending || blocked) return;
    void action.run(async()=>{
      await setProfileImage(next || null);
      block(true);
      return getMyProfileWithETag();
    },result=>{acceptVersion(result);toast.success(t("profile.imageUpdated"));},
    error=>toast.error(t("profile.imageUpdateError"),{description:describe(error)}));
  }
  return <>
    <Panel title={t("profile.identity.title")} body={t("profile.identity.description")}>
      {conflict && <div role="alert" className="notice warning">{t("profile.conflict")}{" · "}{t("profile.conflictDetail")}</div>}
      {blocked && !revision.pending && !action.pending && <div className="notice error" role="alert">
        {t("profile.loadError")}<Button variant="outline" onClick={reloadVersion}>{t("common:routeError.reload")}</Button>
      </div>}
      <form className="stack" onSubmit={event=>{event.preventDefault();save();}}>
        <div className="form-grid">
          {(["firstName","lastName"] as const).map(key=><label key={key} className="field">{t("profile.field."+key)}
            <input id={key==="firstName"?"first-name":"last-name"} autoComplete={key==="firstName" ? "given-name":"family-name"} value={draft[key]} disabled={action.pending}
              onChange={e=>setDraft({...draft,[key]:e.target.value})}/></label>)}
          <label className="field">{t("profile.field.email")}<input disabled dir="ltr" type="email" value={profile.email ?? ""}/>
            <small>{t("profile.emailHint")}</small></label>
          <label className="field">{t("profile.field.phone")}
            <input id="phone-number" type="tel" dir="ltr" autoComplete="tel" value={draft.phone} placeholder={phonePlaceholder()}
              aria-invalid={!valid} disabled={action.pending} onChange={e=>setDraft({...draft,phone:e.target.value})}/>
            <small className={!valid?"danger":""}>{t(valid ? "common:regional.phoneHint":"common:regional.phoneInvalid")}</small></label>
        </div>
        <div className="actions end">
          <Button variant="outline" disabled={action.pending} onClick={()=>{setDraft(original);warn(false);}}>{t("profile.reset")}</Button>
          <Button type="submit" disabled={!ready}>{t(action.pending ? "profile.saving":"profile.save")}</Button>
        </div>
      </form>
    </Panel>
    <Panel title={t("profile.photo.title")} body={t("profile.photo.description")}>
      {can("Files.Upload") && profile.id ?
        <fieldset disabled={blocked || action.pending}><ImageInput value={profile.imageUrl ?? ""} onChange={image} ownerType="User" ownerId={profile.id} shape="circle"/></fieldset> :
        <div className="row"><Avatar size="lg" name={profile.firstName} src={profile.imageUrl}/>
          {profile.imageUrl && <Button variant="outline" disabled={blocked || action.pending} onClick={()=>image("")}>{t("files:imageInput.remove")}</Button>}
        </div>}
    </Panel>
    <Panel title={t("profile.subject.title")} body={t("profile.subject.description")}><code>{profile.id}</code></Panel>
  </>;
}
export function ProfileSettings(){
  const {t} = useTranslation("settings");
  const {user} = useAuth();
  const profile = useData(["profile"],()=>getMyProfileWithETag(),true,undefined,0);
  if(profile.isPending) return <Busy/>;
  if(!profile.data) return <Panel title={t("profile.identity.title")}>
    <ErrorBand message={t("profile.loadError")}/><bdi>{user?.name} {user?.email}</bdi>
    <Button disabled>{t("profile.save")}</Button><Button variant="outline" onClick={()=>void profile.refetch()}>{t("common:routeError.reload")}</Button>
  </Panel>;
  return <ProfileEditor initial={profile.data}/>;
}
