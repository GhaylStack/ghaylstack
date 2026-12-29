import {useState} from "react";
import {useSearchParams} from "react-router-dom";
import {useTranslation} from "react-i18next";
import {Files,FileText,RotateCw} from "lucide-react";
import {toast} from "sonner";
import {listMyFiles,listSharedFiles,type FileAssetDto} from "@/api/files";
import {FileDropzone} from "@/components/file/file-dropzone";
import {FilePreviewDialog} from "@/components/file/file-preview-dialog";
import {EntityPageHeader,EntitySearch,EntityPager} from "@/components/list";
import {Button} from "@/components/ui/button";
import {Result,Empty,Modal} from "@/components/shared";
import {useData,refresh} from "@/hooks/data";
import {formatBytes} from "@/hooks/use-file-upload";
import {formatDate} from "@/lib/list-helpers";

function kind(name:string) {
  if (/\.(jpe?g|png|webp|gif|bmp|avif)$/i.test(name)) return "images";
  if (/\.(zip|tar|gz|rar|7z)$/i.test(name)) return "archives";
  if (/\.(pdf|docx?|xlsx?|pptx?|csv|txt|rtf|odt)$/i.test(name)) return "documents";
  return "other";
}
function Upload({complete}:{complete:()=>void}) {
  const {t} = useTranslation("files");
  return <FileDropzone options={{ownerType:"MyFiles",visibility:"Private",maxBytes:50*1024**2,category:file=>{
    const type = kind(file.name);
    return type==="images" ? "Image" : type==="archives" ? "Archive" : type==="documents" ? "Document":"Other";
  }}} onUploaded={()=>{toast.success(t("dropzone.toastUploaded"));complete();void refresh("files");}}/>;
}

function FileScope({mine}:{mine:boolean}) {
  const {t} = useTranslation("files");
  const [search,setSearch] = useState("");
  const [filter,setFilter] = useState("all");
  const [page,setPage] = useState(1);
  const [selected,select] = useState<FileAssetDto>();
  const query = useData(["files",mine?"mine":"shared",page],()=>mine ? listMyFiles(page) : listSharedFiles(page));
  const section = mine ? "mine":"shared";
  return <>
    {mine && <Upload complete={()=>setPage(1)}/>}
    <div className="filters">
      <EntitySearch placeholder={t("search.placeholder")} value={search} onChange={value=>{setSearch(value);setPage(1);}}/>
      <div className="tabs">{["all","documents","images","archives","other"].map(key=>
        <button key={key} type="button" aria-pressed={key===filter} onClick={()=>{setFilter(key);setPage(1);}}>{t("chip."+key)}</button>)}</div>
      <Button variant="outline" onClick={()=>void query.refetch()}><RotateCw/>{t("empty.refresh")}</Button>
    </div>
    <Result query={query}>{rows=>{
      const visible = rows.filter(file=>file.originalFileName.toLowerCase().includes(search.toLowerCase()) &&
        (filter==="all" || kind(file.originalFileName)===filter));
      return <>
        <small aria-live="polite">{t(visible.length===rows.length ? "count.total":"count.showing",{count:rows.length,shown:visible.length})}</small>
        {visible.length ? <div className="panel flush">{visible.map(file=>
          <button type="button" className="record file-row" key={file.id} onClick={()=>select(file)}>
            <FileText/><div className="vertical"><strong dir="auto">{file.originalFileName}</strong>
              <small><bdi>{formatBytes(file.sizeBytes)}</bdi>{" · "}<bdi>{formatDate(file.createdAtUtc)}</bdi>
                {!mine && <>{" · "}{t("card.by")} <bdi>{file.createdByUserId}</bdi></>}</small></div>
            <span className="badge push">{t(file.visibility==="Public" ? "visibility.public":"visibility.private")}</span>
          </button>)}</div> :
          rows.length ? <Empty title={t("empty.noMatch.title")} body={t("empty.noMatch.body")}/> :
            <Empty title={t("empty."+section+".title")} body={t("empty."+section+".body")}/>}
        <EntityPager page={page} totalPages={page+Number(rows.length===20)} hasNext={rows.length===20} hasPrev={page>1}
          onNext={()=>setPage(page+1)} onPrev={()=>setPage(page-1)}/>
      </>;
    }}</Result>
    {selected && <FilePreviewDialog fileAssetId={selected.id} initial={selected} onClose={()=>select(undefined)}/>}
  </>;
}
export function MyFilesPage(){
  const {t} = useTranslation("files");
  const [mine,setMine] = useState(true);
  const [params,update] = useSearchParams();
  function close() {
    const rest = new URLSearchParams(params);
    rest.delete("create");update(rest,{replace:true});
  }
  return <>
    <EntityPageHeader icon={Files} title={t("page.title")} description={t("page.description")}/>
    <div className="tabs" role="tablist" aria-label={t("tabs.aria")}>
      {["mine","shared"].map((key,index)=>{
        const selected = mine===(index===0);
        return <button type="button" role="tab" key={key} id={"scope-"+key} aria-selected={selected}
          aria-controls="file-list" tabIndex={selected?0:-1} onClick={()=>setMine(index===0)} onKeyDown={event=>{
            if (!["ArrowRight","ArrowLeft","Home","End"].includes(event.key)) return;
            event.preventDefault();
            const next = event.key==="Home" || (event.key!=="End" && !mine);
            setMine(next);
            document.getElementById(next?"scope-mine":"scope-shared")?.focus();
          }}>{t("tabs."+key)}</button>;
      })}
    </div>
    <div className="stack" role="tabpanel" id="file-list" aria-labelledby={mine?"scope-mine":"scope-shared"}>
      <FileScope key={String(mine)} mine={mine}/>
    </div>
    {params.has("create") && <Modal open title={t("dropzone.caption.idle")} close={close}>
      <Upload complete={()=>{setMine(true);close();}}/>
    </Modal>}
  </>;
}
