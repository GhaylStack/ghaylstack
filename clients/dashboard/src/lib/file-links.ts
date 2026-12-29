import {getFileDownloadUrl} from "@/api/files";
import {httpAsset} from "./branding-assets";
import {download} from "./download";
import i18n from "@/i18n";
export async function authorizedUrl(fileId:string, inline=false) {
  const granted = await getFileDownloadUrl(fileId,{inline});
  const safe = httpAsset(granted.url);
  if (!safe) throw new Error(i18n.t("files:preview.fetchFailed"));
  if (Date.parse(granted.expiresAt) <= Date.now()) throw new Error(i18n.t("files:preview.expired"));
  return safe.href;
}
export async function downloadFile(fileId:string,name:string) {
  const href = await authorizedUrl(fileId);
  download(href,name);
}
