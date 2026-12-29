import { useEffect, useRef, useState } from "react"
import { useTranslation } from "react-i18next"
import type { ParseKeys, TFunction } from "i18next"
import { requestUploadUrl, finalizeUpload, type FileAssetDto, type PresignedUploadResponse, type VisibilityValue } from "@/api/files"
import { currentSession } from "@/auth/token-store"
import { ApiRequestError } from "@/lib/api-client"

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

export class UploadError extends Error {
  readonly messageKey: ParseKeys<"common">
  readonly params?: Record<string, string | number>
  constructor(messageKey: ParseKeys<"common">, params?: Record<string, string | number>) {
    super(messageKey)
    this.name = "UploadError"
    this.messageKey = messageKey
    this.params = params
  }
}

export function formatBytes(bytes: number) {
  if (bytes < 1024) return bytes + " B"
  if (bytes < 1024 ** 2) return (bytes / 1024).toFixed(1) + " KB"
  if (bytes < 1024 ** 3) return (bytes / 1024 ** 2).toFixed(1) + " MB"
  return (bytes / 1024 ** 3).toFixed(2) + " GB"
}

export function describeUploadError(e: unknown, t: TFunction<"common">, fallback?: string): string {
  if (e instanceof UploadError) {
    if (e.messageKey === "upload.extensionNotAllowed") {
      return t("upload.extensionNotAllowed", { extension: e.params?.extension || t("upload.noExtension") })
    }
    return t(e.messageKey, e.params ?? {})
  }
  if (e instanceof ApiRequestError) return e.problem?.detail || e.problem?.title || fallback || t("upload.unknownError")
  if (e instanceof DOMException && e.name === "AbortError") return t("upload.cancelled")
  if (e instanceof TypeError) return t("upload.networkError")
  return fallback || t("upload.unknownError")
}

function validate(file: File, options: UploadOptions) {
  const { allowedExtensions, maxBytes } = options
  if (allowedExtensions?.length) {
    const extension = file.name.match(/\.([^./\\]+)$/)?.[1]?.toLowerCase()
    if (!extension || !allowedExtensions.some(value => value.toLowerCase().replace(/^\./, "") === extension)) {
      throw new UploadError("upload.extensionNotAllowed", { extension: extension ? "." + extension : "" })
    }
  }
  if (maxBytes !== undefined && file.size > maxBytes) {
    throw new UploadError("upload.tooLarge", { size: formatBytes(file.size), limit: formatBytes(maxBytes) })
  }
}

function sendFile(file: File, slot: PresignedUploadResponse, signal: AbortSignal, onProgress: (n: number) => void) {
  return new Promise<void>((resolve, reject) => {
    const xhr = new XMLHttpRequest()
    const url = new URL(slot.uploadUrl, location.origin)
    if (!/^https?:$/.test(url.protocol) || url.username || url.password) throw new UploadError("upload.networkError")
    signal.throwIfAborted()
    xhr.open("PUT", url.href)
    xhr.withCredentials = false
    for (const [name, value] of Object.entries(slot.requiredHeaders ?? {})) {
      if (!/^(?:authorization|cookie|tenant|x-ghayl-app)$/i.test(name)) xhr.setRequestHeader(name, value)
    }
    const cancel = () => xhr.abort()
    signal.addEventListener("abort", cancel, { once: true })
    xhr.upload.onprogress = event => onProgress(event.loaded)
    xhr.onerror = xhr.ontimeout = () => reject(new UploadError("upload.networkError"))
    xhr.onabort = () => reject(new UploadError("upload.cancelled"))
    xhr.onloadend = () => signal.removeEventListener("abort", cancel)
    xhr.onload = () => {
      if (xhr.status >= 200 && xhr.status < 300) resolve()
      else reject(new UploadError("upload.putFailed", { status: xhr.status }))
    }
    xhr.send(file)
  })
}

export function useFileUpload(options: UploadOptions): UseFileUploadResult {
  const { t } = useTranslation()
  const [progress, setProgress] = useState<UploadProgress | null>(null)
  const active = useRef<AbortController | null>(null)
  const cancel = () => active.current?.abort()

  useEffect(() => () => {
    active.current?.abort()
    active.current = null
  }, [])

  async function upload(file: File): Promise<FileAssetDto> {
    cancel()
    const attempt = new AbortController()
    active.current = attempt
    const signal = AbortSignal.any([currentSession(), attempt.signal])
    const report = (changes: Partial<UploadProgress>) => {
      if (active.current !== attempt) return
      setProgress(previous => previous && { ...previous, ...changes })
    }
    setProgress({ fileName: file.name, totalBytes: file.size, loaded: 0, percent: 0, status: "preparing" })
    try {
      validate(file, options)
      const slot = await requestUploadUrl({
        ownerType: options.ownerType ?? "MyFiles", ownerId: options.ownerId ?? null,
        visibility: options.visibility ?? "Private", fileName: file.name,
        contentType: file.type || "application/octet-stream", sizeBytes: file.size,
        category: typeof options.category === "function" ? options.category(file) : options.category,
      }, signal)
      report({ status: "uploading", fileAssetId: slot.fileAssetId })
      await sendFile(file, slot, signal, loaded =>
        report({ loaded, percent: Math.min(99, Math.floor(loaded * 100 / Math.max(1, file.size))) }))
      signal.throwIfAborted()
      report({ status: "finalizing", loaded: file.size, percent: 99 })
      const fileAsset = await finalizeUpload(slot.fileAssetId, signal)
      signal.throwIfAborted()
      report({ status: "done", fileAsset, percent: 100 })
      return fileAsset
    } catch (failure) {
      const reason = signal.aborted ? new UploadError("upload.cancelled") : failure
      report({ status: "error", error: describeUploadError(reason, t) })
      throw reason
    } finally {
      if (active.current === attempt) active.current = null
    }
  }

  return {
    upload, progress, cancel,
    isUploading: !!progress && progress.status !== "done" && progress.status !== "error",
    reset: () => { cancel(); active.current = null; setProgress(null) },
  }
}
