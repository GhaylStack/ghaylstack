export function download(url:string, name:string) {
  const link = document.createElement("a");
  link.download = name.replace(/[\\/:*?"<>|]/g,"_");
  link.href = url;
  link.referrerPolicy = "no-referrer";
  link.rel = "noopener noreferrer";
  document.body.append(link);
  link.click();
  link.remove();
}
export function saveBlob(blob:Blob,name:string) {
  const url = URL.createObjectURL(blob);
  try { download(url,name); }
  finally { setTimeout(() => URL.revokeObjectURL(url),1000); }
}
