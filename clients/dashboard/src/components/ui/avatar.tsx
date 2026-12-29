import * as React from "react";
type AvatarSize = "xs" | "sm" | "md" | "lg";

import {cn} from "@/lib/cn";
import {httpAsset} from "@/lib/branding-assets";
interface Props extends React.HTMLAttributes<HTMLSpanElement> {
  name?:string|null;
  src?:string|null;
  size?:AvatarSize;
  status?:"online"|"offline"|"warning";
  halo?:boolean;
}
export const Avatar = React.forwardRef<HTMLSpanElement,Props>(function Avatar({name,src,size="md",status,halo,className,...props},ref){
  const [failed,setFailed] = React.useState<string>();
  const url = httpAsset(src)?.href;
  const initials = name?.trim().split(/\s+/).slice(0,2).map(part => Array.from(part)[0]).join("").toUpperCase();
  return <span {...props} ref={ref} className={cn("avatar","avatar-"+size,halo && "halo",className)}>
    {url && url !== failed ? <img src={url} alt="" referrerPolicy="no-referrer" onError={() => setFailed(url)}/> :
      <bdi>{initials || "?"}</bdi>}
    {status && <i className={"presence "+status}/>}
  </span>;
});
