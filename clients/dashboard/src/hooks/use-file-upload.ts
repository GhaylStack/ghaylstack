import type { ParseKeys, TFunction } from "i18next";
import { type FileAssetDto, type VisibilityValue } from "@/api/files";
export type UploadOptions = {
    ownerType?: string;
    ownerId?: string | null;
    category: string | ((file: File) => string);
    visibility?: VisibilityValue;
    allowedExtensions?: string[];
    maxBytes?: number;
};
export type UploadProgress = {
    fileName: string;
    totalBytes: number;
    loaded: number;
    percent: number;
    status: "preparing" | "uploading" | "finalizing" | "done" | "error";
    fileAssetId?: string;
    error?: string;
    fileAsset?: FileAssetDto;
};
export type UseFileUploadResult = {
    upload: (file: File) => Promise<FileAssetDto>;
    progress: UploadProgress | null;
    isUploading: boolean;
    cancel: () => void;
    reset: () => void;
};

import {useState,useRef,useEffect} from "react";
import {useTranslation} from "react-i18next";
import {type PresignedUploadResponse} from "@/api/files";
import {send,id} from "@/api/http";
import {sessionSignal} from "@/auth/token-store";
import {ApiRequestError,isAbort} from "@/lib/api-client";
import {httpAsset} from "@/lib/branding-assets";
import {regionalNumber} from "@/lib/regional";

export class UploadError extends Error {
  readonly messageKey:ParseKeys<"common">;
  readonly params?:Record<string,string|number>;
  constructor(key:ParseKeys<"common">, params?:Record<string,string|number>) {
    super(key);this.name="UploadError";this.messageKey=key;this.params=params;
  }
}
export function describeUploadError(error:unknown,t:TFunction<"common">,fallback?:string) {
  if (isAbort(error)) return t("upload.cancelled");
  if (error instanceof UploadError) return t(error.messageKey,error.params ?? {});
  if (error instanceof ApiRequestError) return error.problem?.detail || error.problem?.title || error.message;
  if (error instanceof TypeError) return t("upload.networkError");
  return fallback || t("upload.unknownError");
}
export function formatBytes(bytes:number) {
  const unit = bytes>=1024**3 ? 3 : bytes>=1024**2 ? 2 : bytes>=1024 ? 1 : 0;
  const decimals = unit===3 ? 2 : unit===0 ? 0 : 1;
  return regionalNumber(bytes / 1024**unit,undefined,{
    minimumFractionDigits:decimals,maximumFractionDigits:decimals,
  })+" "+["B","KB","MB","GB"][unit];
}
export const imageTypes = ["jpg","jpeg","png","webp","gif"];
export function validateFile(file:File,options:UploadOptions) {
  const extension = file.name.includes(".") ? file.name.split(".").at(-1)?.toLowerCase() : undefined;
  const accepted = options.allowedExtensions?.map(ext=>ext.toLowerCase().replace(/^\./,""));
  if (!extension) throw new UploadError("upload.noExtension");
  if (accepted?.length && !accepted.includes(extension)) throw new UploadError("upload.extensionNotAllowed",{extension});
  const maximum = options.maxBytes ?? 50*1024*1024;
  if (file.size>maximum) throw new UploadError("upload.tooLarge",{size:formatBytes(file.size),limit:formatBytes(maximum)});
}

function putFile(target:PresignedUploadResponse,file:File,signal:AbortSignal,progress:(n:number)=>void) {
  return new Promise<void>((resolve,reject)=>{
    signal.throwIfAborted();
    const url = httpAsset(target.uploadUrl);
    if (!url) throw new UploadError("upload.networkError");
    const xhr = new XMLHttpRequest();
    xhr.open("PUT",url.href,true);
    xhr.withCredentials = false;
    xhr.timeout = 300000;
    for(const [header,value] of Object.entries(target.requiredHeaders ?? {})) {
      if (/^(authorization|proxy-authorization|cookie|tenant)$/i.test(header)) throw new UploadError("upload.networkError");
      xhr.setRequestHeader(header,value);
    }
    const abort = ()=>xhr.abort();
    signal.addEventListener("abort",abort,{once:true});
    xhr.upload.onprogress=event=>progress(event.loaded);
    xhr.onloadend=()=>signal.removeEventListener("abort",abort);
    xhr.onerror=xhr.ontimeout=()=>reject(new UploadError("upload.networkError"));
    xhr.onabort=()=>reject(new DOMException("Upload canceled","AbortError"));
    xhr.onload=()=>{
      if(xhr.status>=200 && xhr.status<300) resolve();
      else reject(new UploadError("upload.putFailed",{status:xhr.status}));
    };
    xhr.send(file);
  });
}

export function useFileUpload(options:UploadOptions):UseFileUploadResult {
  const {t} = useTranslation();
  const [progress,update] = useState<UploadProgress|null>(null);
  const active = useRef<AbortController|null>(null);
  useEffect(()=>()=>{
    active.current?.abort();
    active.current=null;
  },[]);
  async function upload(file:File) {
    active.current?.abort();
    const controller = new AbortController();
    active.current=controller;
    const signal = AbortSignal.any([sessionSignal(),controller.signal]);
    const start:UploadProgress = {fileName:file.name,totalBytes:file.size,loaded:0,percent:0,status:"preparing"};
    update(start);
    const patch = (state:Partial<UploadProgress>)=>{
      if(active.current===controller) update(old=>({...old ?? start,...state}));
    };
    try {
      validateFile(file,options);
      const target = await send<PresignedUploadResponse>("POST","/files/upload-url",{
        ownerType:options.ownerType ?? "MyFiles",ownerId:options.ownerId ?? null,fileName:file.name,
        contentType:file.type || "application/octet-stream",sizeBytes:file.size,visibility:options.visibility ?? "Private",
        category:typeof options.category==="function" ? options.category(file):options.category,
      },{signal});
      signal.throwIfAborted();
      patch({status:"uploading",fileAssetId:target.fileAssetId});
      await putFile(target,file,signal,loaded=>patch({loaded,percent:Math.min(99,Math.round(100*loaded/Math.max(1,file.size)))}));
      signal.throwIfAborted();
      patch({status:"finalizing",loaded:file.size,percent:99});
      const asset = await send<FileAssetDto>("POST","/files/"+id(target.fileAssetId)+"/finalize",undefined,{signal});
      signal.throwIfAborted();
      patch({status:"done",percent:100,fileAsset:asset});
      return asset;
    } catch(error) {
      patch({status:"error",error:describeUploadError(error,t)});
      throw error;
    } finally { if(active.current===controller) active.current=null; }
  }
  return {
    upload,progress,isUploading:!!progress && !["done","error"].includes(progress.status),
    cancel:()=>active.current?.abort(),
    reset:()=>{active.current?.abort();active.current=null;update(null);},
  };
}
