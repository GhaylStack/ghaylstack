import { useState } from "react"
import { useTranslation } from "react-i18next"
import { toast } from "sonner"
import { getFileMetadata } from "@/api/files"
import { currentSession } from "@/auth/token-store"
import { describeUploadError, formatBytes, useFileUpload } from "@/hooks/use-file-upload"
import { safeBrandAsset } from "@/lib/branding-assets"
import { cn } from "@/lib/cn"
import { Button } from "@/components/ui/button"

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

export function ImageInput({ value, onChange, ownerType, ownerId, allowedExtensions = ["jpg", "jpeg", "png", "webp", "gif"],
  maxBytes = 10 * 1024 ** 2, shape = "square", className }: Props) {
  const { t } = useTranslation()
  const uploader = useFileUpload({ ownerType, ownerId, category: "Image", allowedExtensions, maxBytes, visibility: "Public" })
  const [saving, setSaving] = useState(false)
  const url = safeBrandAsset(value)

  async function choose(file: File) {
    const session = currentSession()
    setSaving(true)
    try {
      const finalized = await uploader.upload(file)
      session.throwIfAborted()
      const metadata = await getFileMetadata(finalized.id)
      session.throwIfAborted()
      const permanent = metadata.publicUrl
      if (!permanent || /[?&](?:x-amz-|signature=|sig=)/i.test(permanent)) throw new Error()
      onChange(permanent)
    } catch (error) {
      if (!session.aborted) toast.error(describeUploadError(error, t, t("imageInput.uploadFailed")))
    } finally {
      setSaving(false)
    }
  }

  return <div className={cn("stack", className)}>
    <div className="inline">
      {url && <img referrerPolicy="no-referrer" className={cn("image-preview", shape)} src={url} alt="" />}
      <label className="field grow">
        {t(url ? "imageInput.replace" : "imageInput.choose")}
        <input type="file" disabled={saving} accept={allowedExtensions.map(ext => "." + ext.replace(/^\./, "")).join(",")}
          onChange={event => {
            const file = event.target.files?.[0]
            if (file) void choose(file)
            event.target.value = ""
          }} />
        <small>{t("imageInput.formats", { size: formatBytes(maxBytes) })}</small>
      </label>
      {value && <Button variant="outline" disabled={saving} onClick={() => onChange("")}>{t("imageInput.remove")}</Button>}
    </div>
    {uploader.isUploading && <>
      <progress aria-label={t("imageInput.upload")} max={100} value={uploader.progress?.percent} />
      <Button variant="outline" onClick={uploader.cancel}>{t("actions.cancel")}</Button>
    </>}
    {uploader.progress?.error && <div role="alert">{uploader.progress.error}</div>}
  </div>
}
