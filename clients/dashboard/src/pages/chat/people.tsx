import {useState} from "react";
import {useTranslation} from "react-i18next";
import {type ChannelDto} from "@/api/chat";
import {searchUsers} from "@/api/identity";
import {useAccess} from "@/auth/use-auth";
import {useDebounced,useData} from "@/hooks/data";
import {useUserDisplay,userName} from "@/lib/use-user-display";
import {usePresence} from "@/realtime/use-presence";
import {Avatar} from "@/components/ui/avatar";
import {Busy,Denied,Result} from "@/components/shared";
import {channelTitle} from "./chat-utils";

export function useChannelName(channel:ChannelDto,self?:string) {
  const peer = channel.type==="DirectMessage" && channel.members.find(member=>member.userId!==self)?.userId || undefined;
  const display = useUserDisplay(peer);
  const online = usePresence(peer);
  const name = peer && display.name!==peer ? display.name : channelTitle(channel,self);
  return {name,peer,online,imageUrl:display.imageUrl};
}

export function PersonSearch({exclude,pick,disabled,adding=false}:{
  exclude:string[];pick:(id:string)=>void;disabled:boolean;adding?:boolean;
}) {
  const {t} = useTranslation("chat");
  const can = useAccess();
  const [input,change] = useState("");
  const term = useDebounced(input.trim());
  const allowed = can("Users.View");
  const users = useData(["users","chat",term],()=>searchUsers({isActive:true,search:term || undefined}),allowed);
  if(!allowed) return <Denied/>;
  return <div className="stack">
    <label className="field">{t(adding ? "settings.addMember":"rail.dmSearchLabel")}
      <input type="search" value={input} placeholder={t(adding ? "settings.addPlaceholder":"rail.dmSearchPlaceholder")}
        onChange={e=>change(e.target.value)}/></label>
    {input.trim()!==term || users.isLoading ? <Busy text={t("rail.dmSearching")}/> :
      <Result query={users}>{data=>{
        const list = data.items.filter(user=>user.id && user.isActive && !exclude.includes(user.id));
        if(!list.length) return <p role="status">{t(adding ? "settings.noMatchesOutside" : term ? "rail.dmNoMatch":"rail.dmNoTeammates",{term})}</p>;
        return <div className="chat-choices"><h3>{t(term ? "rail.dmSearchResults":"rail.dmSuggested")}</h3>
          {list.map(user=><button key={user.id} type="button" className="chat-person" disabled={disabled} onClick={()=>pick(user.id!)}>
            <Avatar name={userName(user)} src={user.imageUrl} size="sm"/>
            <span className="vertical"><bdi>{userName(user)}</bdi><small><bdi>{user.email}</bdi></small></span>
          </button>)}
        </div>;
      }}</Result>}
  </div>;
}
