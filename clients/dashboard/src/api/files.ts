import type { PagedResponse } from "@/api/catalog";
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

import { get, id as encode, params as query, send } from "./http";
import { arrayOf } from "./http";
export const Visibility = {Public:"Public",Private:"Private"} as const;
export const FileAssetStatus = {PendingUpload:"PendingUpload",Available:"Available",Quarantined:"Quarantined"} as const;
const file = (key:string) => "/files/"+encode(key);

export function requestUploadUrl(input: RequestUploadUrlInput): Promise<PresignedUploadResponse> {
  return send("POST","/files/upload-url",input);
}

export function finalizeUpload(fileAssetId: string): Promise<FileAssetDto> {
  return send("POST",file(fileAssetId)+"/finalize");
}

export function getFileMetadata(fileAssetId: string): Promise<FileAssetDto> {
  return get(file(fileAssetId));
}

export function getFileDownloadUrl(fileAssetId: string, options?: {
    inline?: boolean;
}): Promise<PresignedDownloadResponse> {
  return get(file(fileAssetId)+"/url"+query({inline:options?.inline || undefined}));
}

export function listMyFiles(page?: number, pageSize?: number): Promise<FileAssetDto[]> {
  return get<FileAssetDto[] | {items:FileAssetDto[]}>("/files/mine"+query({page:page??1,pageSize:pageSize??20})).then(arrayOf<FileAssetDto>);
}

export function listSharedFiles(page?: number, pageSize?: number): Promise<FileAssetDto[]> {
  return get<FileAssetDto[] | {items:FileAssetDto[]}>("/files/shared"+query({page:page??1,pageSize:pageSize??20})).then(arrayOf<FileAssetDto>);
}

export function changeFileVisibility(fileAssetId: string, visibility: VisibilityValue): Promise<FileAssetDto> {
  return send("PATCH",file(fileAssetId)+"/visibility",{visibility});
}

export function deleteFile(fileAssetId: string): Promise<void> {
  return send("DELETE",file(fileAssetId));
}

export function listTrashedFiles(pageNumber?: number, pageSize?: number): Promise<PagedResponse<FileAssetDto>> {
  return get("/files/trash"+query({pageNumber:pageNumber??1,pageSize:pageSize??20}));
}

export function restoreFile(fileAssetId: string): Promise<void> {
  return send("POST",file(fileAssetId)+"/restore");
}
