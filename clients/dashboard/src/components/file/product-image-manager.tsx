import { type ProductImageDto } from "@/api/catalog";
type Props = {
    productId: string;
    images: ProductImageDto[];
    invalidateKey: readonly unknown[];
    className?: string;
};

import {useState} from "react";
import {useTranslation} from "react-i18next";
import {toast} from "sonner";
import {addProductImage,removeProductImage,setProductThumbnail} from "@/api/catalog";
import {getFileMetadata} from "@/api/files";
import {useAccess} from "@/auth/use-auth";
import {useAction} from "@/hooks/data";
import {imageTypes} from "@/hooks/use-file-upload";
import {httpAsset} from "@/lib/branding-assets";
import {queryClient} from "@/lib/query-client";
import {Confirm,Modal} from "../shared";
import {Button} from "../ui/button";
import {FileDropzone} from "./file-dropzone";
export function ProductImageManager({productId,images,invalidateKey,className}:Props) {
  const {t} = useTranslation("files");
  const [preview,show] = useState<string>();
  const [remove,choose] = useState<ProductImageDto>();
  const action = useAction("products");
  const can = useAccess();
  const manage = can("Catalog.Products.Update");
  function reload() { void queryClient.invalidateQueries({queryKey:invalidateKey}); }
  return <section className={className}>
    <div className="stack">
      <small>{t("pim.count",{count:images.length})}</small>
      {manage && can("Files.Upload") && <FileDropzone disabled={action.pending} accept=".jpg,.jpeg,.webp,.gif,.png"
        options={{ownerType:"Product",ownerId:productId,visibility:"Public",category:"Image",allowedExtensions:imageTypes,maxBytes:10*1024**2}}
        onUploaded={file=>void action.run(async()=>{
          const metadata = await getFileMetadata(file.id);
          const url = metadata.publicUrl;
          if(!url || !httpAsset(url)) throw new Error(t("pim.noPublicUrl"));
          return addProductImage(productId,{url,fileAssetId:file.id});
        },reload)}/>}
      {!images.length && <p>{t("pim.empty")}</p>}
      <div className="tiles">{images.map(image=>{
        const url = httpAsset(image.url)?.href;
        return <article className="panel stack" key={image.id}>
          <button type="button" disabled={!url} aria-label={t("pim.previewImage")} onClick={()=>show(url)}>
            {url && <img src={url} alt="" referrerPolicy="no-referrer"/>}</button>
          {image.isThumbnail && <strong>{t("pim.cover")}</strong>}
          {manage && <div className="actions">
            {!image.isThumbnail && <Button variant="soft" disabled={action.pending}
              onClick={()=>void action.run(()=>setProductThumbnail(productId,image.id),()=>{reload();toast.success(t("pim.toastCoverUpdated"));})}>
              {t("pim.setCover")}</Button>}
            <Button variant="outline" disabled={action.pending} onClick={()=>choose(image)}>{t("pim.remove")}</Button>
          </div>}
        </article>;
      })}</div>
    </div>
    {preview && <Modal open close={()=>show(undefined)} title={t("pim.previewTitle")}><img src={preview} alt={t("pim.previewImage")} referrerPolicy="no-referrer"/></Modal>}
    {remove && <Confirm title={t("pim.detachTitle")} label={t("pim.removeImage")} close={()=>choose(undefined)} pending={action.pending}
      act={()=>void action.run(()=>removeProductImage(productId,remove.id),()=>{reload();choose(undefined);toast.success(t("pim.toastImageRemoved"));})}>
      <p>{t("pim.detachBody")}{remove.isThumbnail && t("pim.detachCoverNote")}</p>
    </Confirm>}
  </section>;
}
