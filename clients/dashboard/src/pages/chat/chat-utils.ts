import { type ChannelDto, type MessageDto } from "@/api/chat";

import i18n from "@/i18n";
import {regionalDate,regionalDateFormatter,regionalDayKey} from "@/lib/regional";

export function orderMessages(pages:MessageDto[][],channelId:string) {
  // Prefer the newest window when adjacent pages overlap during a refetch.
  const messages = new Map<string,MessageDto>();
  for (const page of pages) {
    for (const item of page) {
      if (item.channelId===channelId && !messages.has(item.id)) messages.set(item.id,item);
    }
  }
  return Array.from(messages.values()).sort((a,b)=>Date.parse(a.createdAtUtc)-Date.parse(b.createdAtUtc));
}
export function nextWindow(rows:MessageDto[],size:number) {
  if(rows.length<size) return;
  return rows.reduce((first,item)=>Date.parse(first.createdAtUtc)<Date.parse(item.createdAtUtc) ? first : item).id;
}
export function mentionAt(text:string,offset:number) {
  const term = /(?:^|\s)@([\p{L}\p{N}_.-]{2,})$/u.exec(text.slice(0,offset))?.[1];
  return term ? {term,start:offset-term.length-1,end:offset} : null;
}
export function channelTitle(channel: ChannelDto, selfUserId?: string): string {
  if (channel.name?.trim()) return channel.name.trim();
  if (channel.type==="Channel") return channel.slug || i18n.t("chat:util.unnamedChannel");
  const others = channel.members.filter(member=>member.userId!==selfUserId);
  return others.map(member=>shortenUserId(member.userId)).join(", ") ||
    i18n.t(channel.type==="DirectMessage" ? "chat:util.directMessage" : "chat:util.emptyGroup");
}

export function shortenUserId(userId: string): string {
  return userId.length<=12 ? userId : userId.slice(0,8)+"…";
}

export function dayKey(iso: string): string {
  return Number.isFinite(Date.parse(iso)) ? regionalDayKey(new Date(iso)) : "";
}

export function dayRuleLabel(iso: string): string {
  const key = dayKey(iso);
  if (!key) return "";
  const today = regionalDayKey(new Date());
  if (key===today) return i18n.t("chat:day.today");
  if (Date.parse(today)-Date.parse(key)===86400000) return i18n.t("chat:day.yesterday");
  return regionalDate(new Date(iso));
}

export function shortTime(iso: string): string {
  if (!dayKey(iso)) return "";
  return regionalDateFormatter(undefined,{hour:"2-digit",minute:"2-digit"}).format(new Date(iso));
}

export function shortDateTime(iso: string): string {
  return dayKey(iso) ? regionalDate(new Date(iso))+" · "+shortTime(iso) : "";
}

export function canMerge(a: MessageDto, b: MessageDto): boolean {
  const delay = Date.parse(b.createdAtUtc)-Date.parse(a.createdAtUtc);
  return !a.deletedAtUtc && !b.deletedAtUtc && !b.parentMessageId && a.channelId===b.channelId &&
    a.authorUserId===b.authorUserId && dayKey(a.createdAtUtc)===dayKey(b.createdAtUtc) && delay>=0 && delay<300000;
}

export function groupReactions(message: MessageDto, selfUserId: string | undefined): Array<{
    emoji: string;
    count: number;
    mine: boolean;
}> {
  const groups = new Map<string,{emoji:string;count:number;mine:boolean}>();
  for (const {emoji,userId} of message.reactions ?? []) {
    const group = groups.get(emoji) ?? {emoji,count:0,mine:false};
    group.count += 1;
    group.mine ||= userId===selfUserId;
    groups.set(emoji,group);
  }
  return Array.from(groups.values());
}
