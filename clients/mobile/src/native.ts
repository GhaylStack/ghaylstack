import { fetch as nativeFetch } from "expo/fetch";
import * as Crypto from "expo-crypto";
import * as Documents from "expo-document-picker";
import { Directory, File, FileMode, Paths } from "expo-file-system";
import { Image } from "expo-image";
import * as Photos from "expo-image-picker";
import * as SecureStore from "expo-secure-store";
import { Platform } from "react-native";
import { extension, guid, storageAddress } from "./resources";
import { ApiError, Session, apiOrigin, type Stored, type Vault } from "./session";

const secretKey = "mobile.session.v1";
const access = { keychainAccessible: SecureStore.WHEN_UNLOCKED_THIS_DEVICE_ONLY };

const vault: Vault = {
  async read() {
    const raw = await SecureStore.getItemAsync(secretKey, access);
    if (raw === null) return null;
    try {
      const value: Stored | null = JSON.parse(raw);
      if (value) return value;
    } catch {
      // A malformed record cannot be renewed.
    }
    // Let Session serialize erasure and verify that this read still belongs
    // to the restoring identity before it changes the vault.
    throw new ApiError(401);
  },
  async write(record) {
    if (record) await SecureStore.setItemAsync(secretKey, JSON.stringify(record), access);
    else await SecureStore.deleteItemAsync(secretKey, access);
  },
};

const downloads = "mobile-private";
const pickerCaches = ["DocumentPicker", "ImagePicker"];

async function cleanPrivateFiles() {
  const results = await Promise.allSettled([
    ...[downloads, ...pickerCaches].map(async (name) => {
      const folder = new Directory(Paths.cache, name);
      if (folder.exists) folder.delete();
    }),
    Image.clearMemoryCache(),
    Image.clearDiskCache(),
  ]);
  for (const result of results) {
    if (result.status === "rejected") throw result.reason;
  }
}

function configuredOrigin() {
  try {
    return apiOrigin(process.env.EXPO_PUBLIC_API_URL ?? "", __DEV__);
  } catch {
    return "";
  }
}

const origin = configuredOrigin();
export const configured = Boolean(origin);
export const api = new Session(origin, vault, cleanPrivateFiles, (url, options) =>
  nativeFetch(String(url), options),
);

export const call = <T>(
  path: string,
  method = "GET",
  data?: unknown,
  headers?: Record<string, string>,
) => {
  if (!/^\/?[a-z0-9][a-z0-9-]*(?:[/?]|$)/i.test(path)) {
    return Promise.reject<T>(new Error("Invalid API path"));
  }
  return api.request<T>("/api/v1/" + path.replace(/^\//, ""), {
    method,
    headers,
    body: data === undefined ? undefined : JSON.stringify(data),
  });
};

export type Asset = {
  id: string;
  originalFileName: string;
  contentType: string;
  sizeBytes: number;
  status: string;
};

type UploadGrant = {
  fileAssetId: string;
  uploadUrl: string;
  requiredHeaders: Record<string, string>;
};

async function select(photo: boolean) {
  if (photo) {
    const result = await Photos.launchImageLibraryAsync({ mediaTypes: ["images"] });
    if (result.canceled) return;
    const item = result.assets[0];
    return {
      uri: item.uri,
      fileName: item.fileName || "image.jpg",
      contentType: item.mimeType || "image/jpeg",
      size: item.fileSize,
    };
  }
  const result = await Documents.getDocumentAsync({
    multiple: false,
    copyToCacheDirectory: Platform.OS !== "android",
  });
  if (result.canceled) return;
  const item = result.assets[0];
  return {
    uri: item.uri,
    fileName: item.name,
    contentType: item.mimeType || "application/octet-stream",
    size: item.size,
  };
}

function assertCurrent(signal: AbortSignal) {
  if (signal.aborted || api.signal !== signal || !api.active) throw new ApiError(401);
}

function temporaryInput(file: File) {
  // Only delete picker-owned copies under the application's own cache, never
  // content providers or an original selected elsewhere on the device.
  if (!file.uri.startsWith("file:///")) return false;
  const uri = new URL(file.uri).href;
  return pickerCaches.some((name) => {
    const folder = new URL(new Directory(Paths.cache, name).uri).href.replace(/\/$/, "");
    return uri.startsWith(folder + "/");
  });
}

function storageHeaders(required: Record<string, string> = {}) {
  const headers = new Headers(required);
  for (const name of ["authorization", "proxy-authorization", "tenant", "cookie", "x-ghayl-app"]) {
    if (headers.has(name)) throw new Error("Invalid storage headers");
  }
  return headers;
}

export async function upload(
  ownerType: string,
  ownerId: string | null,
  photo: boolean,
): Promise<Asset | undefined> {
  const signal = api.signal;
  assertCurrent(signal);
  if (ownerId === null ? ownerType !== "MyFiles" : !guid.test(ownerId)) throw new ApiError(400);
  const item = await select(photo);
  if (!item) return;
  const source = new File(item.uri);
  try {
    assertCurrent(signal);
    const { fileName, contentType } = item;
    const sizeBytes = item.size ?? source.info().size;
    if (sizeBytes === undefined || !Number.isSafeInteger(sizeBytes) || sizeBytes < 0) {
      throw new Error("Invalid file size");
    }
    const grant = await call<UploadGrant>("/files/upload-url", "POST", {
      ownerType,
      ownerId,
      fileName,
      contentType,
      sizeBytes,
      visibility: "Private",
      category: /^image\//i.test(contentType) ? "Image" : "Document",
    });
    assertCurrent(signal);
    if (!guid.test(grant.fileAssetId)) throw new ApiError(400);
    const address = storageAddress(grant.uploadUrl, origin, __DEV__);
    const response = await nativeFetch(address, {
      method: "PUT",
      headers: storageHeaders(grant.requiredHeaders),
      body: source,
      redirect: "error",
      credentials: "omit",
      signal,
    });
    if (!response.ok || response.redirected) throw new ApiError(response.status);
    assertCurrent(signal);
    return await call<Asset>("/files/" + grant.fileAssetId + "/finalize", "POST");
  } finally {
    if (temporaryInput(source) && source.exists) source.delete();
  }
}

export async function inlineAddress(id: string) {
  if (!guid.test(id)) throw new ApiError(400);
  const grant = await call<{ url: string }>("/files/" + id + "/url?inline=true");
  return storageAddress(grant.url, origin, __DEV__);
}

export async function preview(id: string) {
  const signal = api.signal;
  assertCurrent(signal);
  if (!guid.test(id)) throw new ApiError(400);
  const asset = await call<Asset>("/files/" + id);
  assertCurrent(signal);
  if (asset.status !== "Available" || asset.id !== id) throw new ApiError(403);
  const address = await inlineAddress(id);
  assertCurrent(signal);
  const folder = new Directory(Paths.cache, downloads);
  folder.create({ idempotent: true, intermediates: true });
  const name = asset.originalFileName;
  const target = new File(folder, Crypto.randomUUID() + "." + extension(name));
  try {
    const response = await nativeFetch(address, { credentials: "omit", redirect: "error", signal });
    if (response.status !== 200 || response.redirected || !response.body)
      throw new ApiError(response.status);
    assertCurrent(signal);
    target.create();
    const writer = target.open(FileMode.WriteOnly);
    const reader = response.body.getReader();
    try {
      for (;;) {
        const chunk = await reader.read();
        assertCurrent(signal);
        if (chunk.done) break;
        await writer.writeBytes(chunk.value);
      }
    } finally {
      writer.close();
      reader.releaseLock();
    }
    assertCurrent(signal);
    return { uri: target.uri, type: asset.contentType, name };
  } catch (error) {
    if (target.exists) target.delete();
    throw error;
  }
}
