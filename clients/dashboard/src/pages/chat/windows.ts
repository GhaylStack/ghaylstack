import {useMemo} from "react";
import {useInfiniteQuery} from "@tanstack/react-query";
import {listChannelMessages,listMessageReplies} from "@/api/chat";
import {sessionScope} from "@/auth/token-store";
import {useAccess} from "@/auth/use-auth";
import {aborted} from "@/lib/api-client";
import {nextWindow,orderMessages} from "./chat-utils";

export function useConversation(channelId:string,parent?:string) {
  const scope = sessionScope();
  const can = useAccess();
  const query = useInfiniteQuery({
    queryKey:[scope,"chat","messages",channelId,parent ?? null],
    enabled:!!channelId && can("Chat.Channels.View"),
    initialPageParam:undefined as string|undefined,
    queryFn:({pageParam,signal})=>{
      if(sessionScope()!==scope || signal.aborted) throw aborted();
      if(parent) return listMessageReplies(parent,{before:pageParam,pageSize:50});
      return listChannelMessages(channelId,{before:pageParam,pageSize:pageParam?50:100});
    },
    getNextPageParam:(last,_pages,before,history)=>{
      const next = nextWindow(last,parent || before ? 50 : 100);
      return next && !history.includes(next) ? next : undefined;
    },
  });
  const rows = useMemo(()=>orderMessages(query.data?.pages ?? [],channelId),[query.data,channelId]);
  return {query,rows};
}
