type Props = {
    value: string;
    onChange: (next: string) => void;
    ownerType: string;
    ownerId?: string | null;
    allowedExtensions?: string[];
    maxBytes?: number;
    shape?: "square" | "circle";
    className?: string;
};

import {useState} from "react";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {getFileMetadata} from "@/api/files";
import {httpAsset} from "@/lib/branding-assets";
import {cn} from "@/lib/cn";
import {imageTypes} from "@/hooks/use-file-upload";
import {Button} from "../ui/button";
import {FileDropzone} from "./file-dropzone";
export function ImageInput({value,onChange,ownerType,ownerId,allowedExtensions=imageTypes,maxBytes=10*1024**2,shape,className}:Props) {
  const {t} = useTranslation("files");
  const [manual,setManual] = useState(false);
  const src = httpAsset(value)?.href;
  return <div className={cn("stack",className)}>
    {src && <img className={shape==="circle" ? "round":""} width={96} height={96} src={src} alt="" referrerPolicy="no-referrer"/>}
    <div className="actions">
      {manual && <Button variant="soft" onClick={()=>setManual(false)}>{t("imageInput.upload")}</Button>}
      {!manual && ownerType!=="User" && <Button variant="outline" onClick={()=>setManual(true)}>{t("imageInput.pasteUrl")}</Button>}
      {value && <Button variant="outline" onClick={()=>onChange("")}>{t("imageInput.remove")}</Button>}
    </div>
    {manual ? <label className="field">{t("imageInput.hintUrl")}<input value={value} dir="ltr" type="url"
      placeholder={t("imageInput.urlPlaceholder")} onChange={e=>onChange(e.target.value)}/></label> :
      <FileDropzone accept={allowedExtensions.map(ext=>"."+ext.replace(/^\./,"")).join(",")}
        caption={String(t(value ? "imageInput.replace":"imageInput.choose"))} failureLabel={t("imageInput.uploadFailed")}
        options={{ownerType,ownerId,category:"Image",visibility:"Public",allowedExtensions,maxBytes}}
        onUploaded={asset=>void getFileMetadata(asset.id).then(meta=>{
          if (meta.publicUrl && httpAsset(meta.publicUrl)) onChange(meta.publicUrl);
          else toast.error(t("imageInput.noPublicUrl"));
        }).catch(()=>toast.error(t("imageInput.uploadFailed")))}/>}
  </div>;
}
