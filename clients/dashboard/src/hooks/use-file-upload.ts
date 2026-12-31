import { useCallback, useEffect, useRef, useState } from "react"
import type { ParseKeys, TFunction } from "i18next"
import { useTranslation } from "react-i18next"
import {
  Visibility,
  type FileAssetDto,
  type PresignedUploadResponse,
  type RequestUploadUrlInput,
  type VisibilityValue,
} from "@/api/files"
import { id, send } from "@/api/http"
import { sessionSignal } from "@/auth/token-store"
import { ApiRequestError, isAbort } from "@/lib/api-client"
import { httpAsset } from "@/lib/branding-assets"
import { regionalNumber } from "@/lib/regional"

export interface UploadOptions {
  category: string | ((file: File) => string)
  ownerType?: string
  ownerId?: string | null
  visibility?: VisibilityValue
  allowedExtensions?: string[]
  maxBytes?: number
}

export interface UploadProgress {
  fileName: string
  totalBytes: number
  loaded: number
  percent: number
  status: "preparing" | "uploading" | "finalizing" | "done" | "error"
  fileAssetId?: string
  error?: string
  fileAsset?: FileAssetDto
}

export interface UseFileUploadResult {
  upload: (file: File) => Promise<FileAssetDto>
  progress: UploadProgress | null
  isUploading: boolean
  cancel: () => void
  reset: () => void
}

type MessageParams = Record<string, string | number>

export class UploadError extends Error {
  readonly messageKey: ParseKeys<"common">
  readonly params?: MessageParams

  constructor(messageKey: ParseKeys<"common">, params?: MessageParams) {
    super(messageKey)
    this.name = "UploadError"
    this.messageKey = messageKey
    if (params !== undefined) this.params = params
  }
}

export function describeUploadError(
  error: unknown,
  t: TFunction<"common">,
  fallback?: string,
): string {
  if (isAbort(error)) return t("upload.cancelled")
  if (error instanceof UploadError) {
    const { messageKey, params } = error
    return params === undefined ? t(messageKey) : t(messageKey, params)
  }
  if (error instanceof ApiRequestError) {
    const explanation = error.problem?.detail || error.problem?.title || error.message
    if (explanation) return explanation
  }
  if (error instanceof TypeError) return t("upload.networkError")
  return fallback || t("upload.unknownError")
}

export const imageTypes = ["jpg", "jpeg", "png", "webp", "gif"]

const KB = 1024
const MB = KB * 1024
const GB = MB * 1024

export function formatBytes(bytes: number): string {
  const [scale, unit, digits]: [number, string, number] =
    bytes >= GB ? [GB, "GB", 2] :
    bytes >= MB ? [MB, "MB", 1] :
    bytes >= KB ? [KB, "KB", 1] :
    [1, "B", 0]

  const value = regionalNumber(bytes / scale, undefined, {
    minimumFractionDigits: digits,
    maximumFractionDigits: digits,
  })
  return value + " " + unit
}

export function validateFile(file: File, options: UploadOptions): void {
  const dot = file.name.lastIndexOf(".")
  if (dot === -1 || dot === file.name.length - 1) {
    throw new UploadError("upload.noExtension")
  }

  const extension = file.name.slice(dot + 1).toLowerCase()
  const allowed = options.allowedExtensions
  if (
    allowed?.length &&
    !allowed.some((item) => item.replace(/^\./, "").toLowerCase() === extension)
  ) {
    throw new UploadError("upload.extensionNotAllowed", { extension })
  }

  const limit = options.maxBytes ?? 50 * MB
  if (file.size > limit) {
    throw new UploadError("upload.tooLarge", {
      size: formatBytes(file.size),
      limit: formatBytes(limit),
    })
  }
}

const disallowedHeader = /^(?:authorization|proxy-authorization|cookie|tenant)$/i

function cancellation(): DOMException {
  return new DOMException("Upload cancelled", "AbortError")
}

function ensureActive(signal: AbortSignal): void {
  if (signal.aborted) throw cancellation()
}

function putFile(
  ticket: PresignedUploadResponse,
  file: File,
  signal: AbortSignal,
  report: (loaded: number) => void,
): Promise<void> {
  const headers = Object.entries(ticket.requiredHeaders ?? {})
  let target: URL | undefined
  try {
    target = httpAsset(ticket.uploadUrl)
  } catch {
    throw new UploadError("upload.networkError")
  }
  if (!target || headers.some(([name]) => disallowedHeader.test(name.trim()))) {
    throw new UploadError("upload.networkError")
  }

  const url = target.href
  return new Promise<void>((resolve, reject) => {
    const request = new XMLHttpRequest()

    function finish(error?: Error) {
      signal.removeEventListener("abort", abort)
      request.upload.onprogress = null
      request.onload = null
      request.onerror = null
      request.ontimeout = null
      request.onabort = null
      if (error) reject(error)
      else resolve()
    }

    function abort() {
      // An XHR that has not started sending may never dispatch its own abort event.
      finish(cancellation())
      request.abort()
    }

    function networkFailure() {
      finish(new UploadError("upload.networkError"))
    }

    try {
      request.open("PUT", url, true)
      request.withCredentials = false
      request.timeout = 300_000
      for (const [name, value] of headers) request.setRequestHeader(name, value)

      request.upload.onprogress = (event) => report(event.loaded)
      request.onerror = networkFailure
      request.ontimeout = networkFailure
      request.onabort = () => finish(cancellation())
      request.onload = () => {
        const { status } = request
        if (status >= 200 && status < 300) finish()
        else finish(new UploadError("upload.putFailed", { status }))
      }

      if (signal.aborted) {
        abort()
        return
      }
      signal.addEventListener("abort", abort, { once: true })
      request.send(file)
    } catch {
      networkFailure()
    }
  })
}

export function useFileUpload(options: UploadOptions): UseFileUploadResult {
  const { t } = useTranslation("common")
  const [progress, setProgress] = useState<UploadProgress | null>(null)
  const active = useRef<AbortController | null>(null)

  const detach = useCallback(() => {
    const previous = active.current
    active.current = null
    previous?.abort()
  }, [])

  useEffect(() => detach, [detach])

  const reset = useCallback(() => {
    detach()
    setProgress(null)
  }, [detach])

  const cancel = useCallback(() => {
    // Keep this attempt visible until its cancellation has been described.
    active.current?.abort()
  }, [])

  const upload = useCallback(async (file: File): Promise<FileAssetDto> => {
    detach()
    const attempt = new AbortController()
    active.current = attempt
    const { signal } = attempt
    const session = sessionSignal()
    const onSessionEnd = () => attempt.abort()
    if (session.aborted) onSessionEnd()
    else session.addEventListener("abort", onSessionEnd, { once: true, signal })

    let current: UploadProgress = {
      fileName: file.name,
      totalBytes: file.size,
      loaded: 0,
      percent: 0,
      status: "preparing",
    }
    setProgress(current)

    function publish(update: Partial<UploadProgress>) {
      if (active.current !== attempt) return
      current = { ...current, ...update }
      setProgress(current)
    }

    try {
      ensureActive(signal)
      validateFile(file, options)
      const input: RequestUploadUrlInput = {
        ownerType: options.ownerType ?? "MyFiles",
        ownerId: options.ownerId ?? null,
        fileName: file.name,
        contentType: file.type || "application/octet-stream",
        sizeBytes: file.size,
        visibility: options.visibility ?? Visibility.Private,
        category: typeof options.category === "function" ? options.category(file) : options.category,
      }

      ensureActive(signal)
      const ticket = await send<PresignedUploadResponse>(
        "POST",
        "/files/upload-url",
        input,
        { signal },
      )

      ensureActive(signal)
      publish({ status: "uploading", fileAssetId: ticket.fileAssetId })
      await putFile(ticket, file, signal, (loaded) => {
        if (signal.aborted || current.status !== "uploading") return
        const percent = Math.min(99, Math.round((loaded / Math.max(1, file.size)) * 100))
        publish({ loaded, percent })
      })

      ensureActive(signal)
      publish({ status: "finalizing", loaded: file.size, percent: 99 })
      const fileAsset = await send<FileAssetDto>(
        "POST",
        `/files/${id(ticket.fileAssetId)}/finalize`,
        undefined,
        { signal },
      )

      ensureActive(signal)
      publish({ status: "done", percent: 100, fileAsset })
      return fileAsset
    } catch (error) {
      if (active.current === attempt) {
        publish({ status: "error", error: describeUploadError(error, t) })
      }
      throw error
    } finally {
      session.removeEventListener("abort", onSessionEnd)
      if (active.current === attempt) active.current = null
    }
  }, [detach, options, t])

  const phase = progress?.status
  const isUploading = phase === "preparing" || phase === "uploading" || phase === "finalizing"
  return { upload, progress, isUploading, cancel, reset }
}
