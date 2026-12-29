import {useState,useId} from "react";
import {useTranslation} from "react-i18next";
import {X} from "lucide-react";
import {useAccess} from "@/auth/use-auth";
import {getUserById,searchUsers,type UserDto} from "@/api/identity";
import {useData,useDebounced} from "@/hooks/data";
import {userName} from "@/lib/use-user-display";
import {describe} from "@/lib/list-helpers";
import {Avatar} from "../ui/avatar";

export function UserPicker({value,onChange,initialSelected,placeholder,disabled}:{
  value:string|null;onChange:(userId:string|null,user:UserDto|null)=>void;initialSelected?:UserDto|null;placeholder?:string;disabled?:boolean;
}) {
  const {t} = useTranslation("tickets");
  const uid = useId();
  const can = useAccess();
  const allowed = can("Users.View");
  const [input,type] = useState("");
  const [show,toggle] = useState(false);
  const [cursor,move] = useState(0);
  const [chosen,remember] = useState<UserDto|null>(null);
  const term = useDebounced(input.trim());
  const active = chosen?.id===value ? chosen : initialSelected?.id===value ? initialSelected : null;
  const detail = useData(["users","display",value],()=>getUserById(value!),allowed && !!value && !active);
  const selected = active || detail.data;
  const matches = useData(["users","picker",term],()=>searchUsers({search:term,isActive:true}),allowed && !!term && show && !disabled && !value);
  const options = term===input.trim() ? matches.data?.items.filter(user=>user.isActive && user.id) ?? [] : [];
  function pick(user:UserDto|null) {
    if (disabled || (user && (!user.id || !user.isActive))) return;
    onChange(user?.id ?? null,user);remember(user);type("");move(0);toggle(false);
  }
  if(value) return <div className="row selected-user">
    <Avatar name={userName(selected) || value} src={selected?.imageUrl} size="sm"/>
    <span className="vertical"><bdi>{userName(selected) || value}</bdi><small><bdi>{selected?.email}</bdi></small></span>
    <button type="button" disabled={disabled} className="icon" onClick={()=>pick(null)} aria-label={t("userPicker.clearSelection")}><X/></button>
  </div>;
  const label = placeholder || t("userPicker.searchPlaceholder");
  return <div className="combo" onBlur={event=>{if(!event.currentTarget.contains(event.relatedTarget))toggle(false);}}>
    <input role="combobox" autoComplete="off" value={input} disabled={disabled || !allowed} aria-autocomplete="list"
      aria-label={label} placeholder={label} aria-expanded={show && !!input} aria-controls={uid}
      aria-activedescendant={show && options[cursor] ? uid+"-"+cursor : undefined}
      onFocus={()=>toggle(true)} onChange={event=>{type(event.target.value);move(0);toggle(true);}}
      onKeyDown={event=>{
        if(event.key==="Escape" && show){event.stopPropagation();toggle(false);}
        if(!show) return;
        if(event.key==="Enter" && input) {event.preventDefault();if(options[cursor])pick(options[cursor]);}
        if(["ArrowUp","ArrowDown"].includes(event.key)){
          event.preventDefault();const next = Math.max(0,Math.min(options.length-1,cursor+(event.key==="ArrowDown"?1:-1)));
          move(next);document.getElementById(uid+"-"+next)?.scrollIntoView({block:"nearest"});
        }
      }}/>
    <div className="options" id={uid} role="listbox" aria-label={t("userPicker.results")} hidden={!show || !input}>
      {options.map((user,index)=><button key={user.id} type="button" role="option" aria-selected={index===cursor}
        id={uid+"-"+index} className={cursor===index ? "active":""} onMouseDown={e=>e.preventDefault()} onClick={()=>pick(user)}>
        <Avatar name={userName(user)} src={user.imageUrl} size="sm"/><span><bdi>{userName(user)}</bdi><br/><small><bdi>{user.email}</bdi></small></span>
      </button>)}
      {!options.length && <small role="status">{matches.isError ? describe(matches.error) :
        t(term!==input.trim() || matches.isLoading ? "userPicker.searching":"userPicker.noMatch",{term:input})}</small>}
    </div>
  </div>;
}
