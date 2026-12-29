import type { PagedResponse } from "@/lib/api-types"
import { apiFetch } from "@/lib/api-client"
import { post, segment, search } from "./transport"

export const Visibility = { Public: "Public", Private: "Private" } as const
export const FileAssetStatus = {
  PendingUpload: "PendingUpload", Available: "Available", Quarantined: "Quarantined",
} as const

export type VisibilityValue = (typeof Visibility)[keyof typeof Visibility];
export type FileAssetStatusValue = (typeof FileAssetStatus)[keyof typeof FileAssetStatus];
export type FileAssetDto = {
    id: string;
    ownerType: string;
    ownerId?: string | null;
    originalFileName: string;
    contentType: string;
    sizeBytes: number;
    visibility: VisibilityValue;
    status: FileAssetStatusValue;
    scanStatus: number;
    createdAtUtc: string;
    publicUrl?: string | null;
    createdByUserId: string;
    deletedOnUtc?: string | null;
    deletedBy?: string | null;
};
export type PresignedUploadResponse = {
    fileAssetId: string;
    uploadUrl: string;
    requiredHeaders: Record<string, string>;
    expiresAt: string;
};
export type PresignedDownloadResponse = {
    url: string;
    expiresAt: string;
};
export type RequestUploadUrlInput = {
    ownerType: string;
    ownerId?: string | null;
    fileName: string;
    contentType: string;
    sizeBytes: number;
    visibility: VisibilityValue;
    category: string;
};

const file = (id: string) => "/files/" + segment(id)
export function requestUploadUrl(input: RequestUploadUrlInput, signal?: AbortSignal) {
  return post<PresignedUploadResponse>("/files/upload-url", input, { signal })
}
export const finalizeUpload = (id: string, signal?: AbortSignal) => post<FileAssetDto>(file(id) + "/finalize", {}, { signal })
export const getFileMetadata = (id: string) => apiFetch<FileAssetDto>(file(id))
export function getFileDownloadUrl(id: string, options?: { inline?: boolean }) {
  return apiFetch<PresignedDownloadResponse>(file(id) + "/url" + (options?.inline ? "?inline=true" : ""))
}

export function listMyFiles(page = 1, pageSize = 20) {
  return apiFetch<FileAssetDto[]>(search("/files/mine", { page, pageSize }))
}
export function listSharedFiles(page = 1, pageSize = 20) {
  return apiFetch<FileAssetDto[]>(search("/files/shared", { page, pageSize }))
}
export function changeFileVisibility(id: string, visibility: VisibilityValue) {
  return apiFetch<FileAssetDto>(file(id) + "/visibility", { method: "PATCH", body: JSON.stringify({ visibility }) })
}
export const deleteFile = (id: string) => apiFetch<void>(file(id), { method: "DELETE" })
export function listTrashedFiles(pageNumber = 1, pageSize = 20) {
  return apiFetch<PagedResponse<FileAssetDto>>(search("/files/trash", { pageNumber, pageSize }))
}
export const restoreFile = (id: string) => post<void>(file(id) + "/restore")
