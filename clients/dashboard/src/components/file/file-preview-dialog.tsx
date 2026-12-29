import { type FileAssetDto } from "@/api/files";
type Props = {
    fileAssetId: string | null;
    initial?: FileAssetDto;
    onClose: () => void;
    onDeleted?: (fileAssetId: string) => void;
};

import {useState} from "react";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {getFileMetadata,deleteFile,changeFileVisibility} from "@/api/files";
import {useAuth,useAccess} from "@/auth/use-auth";
import {useData,useAction} from "@/hooks/data";
import {formatBytes} from "@/hooks/use-file-upload";
import {authorizedUrl,downloadFile} from "@/lib/file-links";
import {formatTimestamp} from "@/lib/list-helpers";
import {Modal,Result,Confirm} from "../shared";
import {Button} from "../ui/button";
import {Switch} from "../ui/switch";

function Preview({asset}:{asset:FileAssetDto}) {
  const {t} = useTranslation("files");
  const text = /^(text\/(plain|csv)|application\/json)/.test(asset.contentType) && asset.sizeBytes <= 1024*1024;
  const image = /^image\/(png|jpeg|webp|gif|avif|bmp)/.test(asset.contentType);
  const pdf = asset.contentType==="application/pdf";
  const [failed,setFailed] = useState(false);
  const preview = useData(["files","inline",asset.id],async signal=>{
    const url = await authorizedUrl(asset.id,true);
    if(!text) return {url};
    signal.throwIfAborted();
    const response = await fetch(url,{signal,credentials:"omit",referrerPolicy:"no-referrer",redirect:"error"});
    if(!response.ok) throw new Error(t("preview.fetchFailed"));
    return {url,content:await response.text()};
  },asset.status==="Available" && (image||text||pdf),undefined,0);
  if(asset.status!=="Available") return <p>{t(asset.status==="Quarantined" ? "preview.quarantined":"preview.notFinalized")}</p>;
  if(!text && !image && !pdf) return <p>{t("preview.notAvailable")}</p>;
  return <Result query={preview}>{data=>failed ? <div role="alert">{t("preview.expired")}
    <Button onClick={()=>{void preview.refetch();setFailed(false);}}>{t("preview.retry")}</Button></div> :
    text ? <pre>{"content" in data && data.content}</pre> :
    image ? <img src={data.url} alt={asset.originalFileName} referrerPolicy="no-referrer" onError={()=>setFailed(true)}/> :
    <iframe title={asset.originalFileName} referrerPolicy="no-referrer" src={data.url} sandbox="" className="pdf-preview"/>}</Result>;
}
export function FilePreviewDialog({fileAssetId,initial,onClose,onDeleted}:Props) {
  const {t} = useTranslation("files");
  const {user} = useAuth();
  const can = useAccess();
  const read = useData(["files","metadata",fileAssetId],()=>getFileMetadata(fileAssetId!),!!fileAssetId);
  const action = useAction("files");
  const link = useAction();
  const [confirm,setConfirm] = useState(false);
  return <Modal open={!!fileAssetId} close={onClose} title={read.data?.originalFileName || initial?.originalFileName || t("preview.fallbackName")} className="wider">
    <Result query={read}>{asset=>{
      const own = Boolean(user?.id && user.id===asset.createdByUserId && asset.ownerType==="MyFiles");
      const shared = asset.visibility==="Public";
      const lifecycle = asset.status==="Available" ? "available" : asset.status==="PendingUpload" ? "pending" : "quarantined";
      return <>
        <Preview asset={asset}/>
        <dl className="facts">
          <dt>{t("preview.meta.contentType")}</dt><dd><bdi>{asset.contentType}</bdi></dd>
          <dt>{t("preview.meta.size")}</dt><dd dir="ltr">{formatBytes(asset.sizeBytes)}</dd>
          <dt>{t("preview.meta.created")}</dt><dd><bdi>{formatTimestamp(asset.createdAtUtc)}</bdi></dd>
          <dt>{t("preview.meta.fileId")}</dt><dd><bdi>{asset.id}</bdi></dd>
          <dt>{t("preview.meta.ownerType")}</dt><dd>{asset.ownerType}</dd>
          <dt>{t("preview.meta.uploadedBy")}</dt><dd><bdi>{asset.createdByUserId}</bdi></dd>
          <dt>{t("preview.meta.status")}</dt><dd>{t("preview.status."+lifecycle)}</dd>
          <dt>{t("preview.meta.visibility")}</dt><dd className="row">{t(shared ? "visibility.public":"visibility.private")}
            {own && can("Files.Upload") ? <Switch checked={shared} disabled={action.pending || asset.status!=="Available"} aria-label={t("preview.meta.toggleAria")}
              onCheckedChange={next=>void action.run(()=>changeFileVisibility(asset.id,next?"Public":"Private"),()=>{
                toast.success(t(next ? "preview.toastNowPublic":"preview.toastNowPrivate"));
              })}/> : <small>{t("preview.meta.readOnly")}</small>}</dd>
        </dl>
        <small>{t(shared ? "preview.meta.publicHint":"preview.meta.privateHint")}</small>
        <div className="actions">
          <Button disabled={asset.status!=="Available" || link.pending} onClick={()=>void link.run(()=>downloadFile(asset.id,asset.originalFileName))}>{t("preview.download")}</Button>
          {own && can("Files.DeleteOwn") && <Button disabled={action.pending} variant="destructive" onClick={()=>setConfirm(true)}>{t("preview.delete")}</Button>}
        </div>
        {own && can("Files.DeleteOwn") && confirm && <Confirm title={t("preview.confirmDelete")} label={t("preview.confirmDeleteButton")} pending={action.pending}
          close={()=>setConfirm(false)} act={()=>void action.run(()=>deleteFile(asset.id),()=>{
            toast.success(t("preview.toastDeleted"));onDeleted?.(asset.id);onClose();
          })}><bdi>{asset.originalFileName}</bdi></Confirm>}
      </>;
    }}</Result>
  </Modal>;
}
