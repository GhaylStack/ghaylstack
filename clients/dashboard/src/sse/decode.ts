import type {SseEvent} from "./sse-context";

// A line break can span network chunks. Decode bytes first and keep the incomplete line.
export function eventDecoder(accept:(event:SseEvent)=>void) {
  const decoder = new TextDecoder();
  let pending = "";
  let fields:string[] = [];
  let id = "", type = "";
  let sequence = 0;
  function line(input:string) {
    if (!input) {
      if(fields.length) {
        const rawData = fields.join("\n");
        let data:unknown = rawData;
        try { data = JSON.parse(rawData); } catch { /* The server may send text. */ }
        accept({type:type || "message",id:id || String(++sequence),data,rawData,receivedAt:Date.now()});
      }
      fields=[];
      type="";
      return;
    }
    if(input.startsWith(":")) return;
    const cut = input.indexOf(":");
    const field = cut<0 ? input : input.slice(0,cut);
    const value = cut<0 ? "" : input.slice(cut+1).replace(/^ /,"");
    if (field==="event") type=value;
    if (field==="id" && !value.includes("\0")) id=value;
    if (field==="data") fields.push(value);
  }
  return (chunk?:Uint8Array) => {
    pending += decoder.decode(chunk,{stream:chunk!==undefined});
    let start = 0;
    for (let i=0;i<pending.length;i++) {
      if (pending[i]!=="\n" && pending[i]!=="\r") continue;
      if (pending[i]==="\r" && i===pending.length-1 && chunk) break;
      line(pending.slice(start,i));
      if (pending[i]==="\r" && pending[i+1]==="\n") i++;
      start = i+1;
    }
    pending=pending.slice(start);
  };
}
