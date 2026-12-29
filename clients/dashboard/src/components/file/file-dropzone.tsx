import { type UploadOptions } from "@/hooks/use-file-upload";
import type { FileAssetDto } from "@/api/files";
type Props = {
    options: UploadOptions;
    onUploaded?: (asset: FileAssetDto) => void;
    disabled?: boolean;
    accept?: string;
    className?: string;
    caption?: string;
    failureLabel?: string;
};

import {useRef,useState} from "react";
import {useTranslation} from "react-i18next";
import {UploadCloud} from "lucide-react";
import {formatBytes,useFileUpload} from "@/hooks/use-file-upload";
import {cn} from "@/lib/cn";
import {Button} from "../ui/button";
export function FileDropzone({options,onUploaded,disabled,accept,className,caption,failureLabel}:Props) {
  const {t} = useTranslation("files");
  const picker = useRef<HTMLInputElement>(null);
  const [over,highlight] = useState(false);
  const {upload,progress,isUploading,cancel,reset} = useFileUpload(options);
  function choose(file?:File) {
    if(!file || disabled || isUploading) return;
    void upload(file).then(asset=>onUploaded?.(asset)).catch(()=>{});
  }
  return <div className={cn("dropzone stack",over && "over",className)}
    onDragOver={event=>{event.preventDefault();highlight(true);}} onDragLeave={()=>highlight(false)}
    onDrop={event=>{event.preventDefault();highlight(false);choose(event.dataTransfer.files[0]);}}>
    <input ref={picker} type="file" accept={accept} hidden disabled={disabled} aria-label={caption || t("dropzone.caption.idle")}
      onChange={event=>{choose(event.target.files?.[0]);event.target.value="";}}/>
    <button type="button" disabled={disabled || isUploading} className="stack" onClick={()=>picker.current?.click()}>
      <UploadCloud/><strong>{caption || t("dropzone.caption.idle")}</strong>
      <small>{options.allowedExtensions ? t("dropzone.detail.allowed",{ext:options.allowedExtensions.join(", ")}) : t("dropzone.detail.dropAFile")}
        {t("dropzone.detail.upTo",{size:formatBytes(options.maxBytes ?? 50*1024**2)})}</small>
    </button>
    {progress && <div className="stack">
      <div role={progress.error ? "alert":"status"}>
        {progress.error && failureLabel && <strong>{failureLabel}</strong>}
        <p>{progress.error || t("dropzone.caption."+progress.status,{name:progress.fileName})}</p>
      </div>
      <progress value={progress.percent} max={100} aria-label={t("dropzone.progressAria")}/>
      <div className="apart"><small>{t("dropzone.detail.uploading",{loaded:formatBytes(progress.loaded),total:formatBytes(progress.totalBytes)})}</small>
        <Button size="sm" variant="outline" onClick={isUploading ? cancel:reset}>{t(isUploading ? "dropzone.cancel":"dropzone.dismiss")}</Button></div>
    </div>}
  </div>;
}
