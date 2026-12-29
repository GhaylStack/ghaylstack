export type ChannelTypeValue = (typeof ChannelType)[keyof typeof ChannelType];
export type ChannelMemberRoleValue = (typeof ChannelMemberRole)[keyof typeof ChannelMemberRole];
export type ChannelMemberDto = {
    id: string;
    userId: string;
    role: ChannelMemberRoleValue;
    joinedAtUtc: string;
    lastReadMessageId?: string | null;
};
export type ChannelDto = {
    id: string;
    type: ChannelTypeValue;
    name?: string | null;
    slug?: string | null;
    description?: string | null;
    isPrivate: boolean;
    createdByUserId: string;
    createdAtUtc: string;
    updatedAtUtc?: string | null;
    lastMessageAtUtc?: string | null;
    unreadCount: number;
    members: ChannelMemberDto[];
};
export type MessageAttachmentDto = {
    id: string;
    fileAssetId?: string | null;
    url: string;
    contentType: string;
    originalFileName: string;
    sizeBytes: number;
};
export type MessageReactionDto = {
    id: string;
    messageId: string;
    userId: string;
    emoji: string;
    createdAtUtc: string;
};
export type MessageDto = {
    id: string;
    channelId: string;
    authorUserId: string;
    body?: string | null;
    parentMessageId?: string | null;
    replyCount: number;
    editedAtUtc?: string | null;
    deletedAtUtc?: string | null;
    createdAtUtc: string;
    attachments: MessageAttachmentDto[];
    reactions: MessageReactionDto[];
    isPinned?: boolean;
    pinnedByUserId?: string | null;
    pinnedAtUtc?: string | null;
};
export type SendMessageInput = {
    channelId: string;
    body: string;
    parentMessageId?: string | null;
    attachments?: {
        fileAssetId?: string | null;
        url: string;
        contentType: string;
        fileName: string;
        sizeBytes: number;
    }[];
    idempotencyKey?: string;
};
export type PresenceEntry = {
    userId: string;
    online: boolean;
};

import { get, id as encode, params as query, send } from "./http";
import { arrayOf } from "./http";
export const ChannelType = {DirectMessage:"DirectMessage", GroupMessage:"GroupMessage", Channel:"Channel"} as const;
export const ChannelMemberRole = {Member:"Member",Admin:"Admin"} as const;
const channel = (key:string) => "/chat/channels/"+encode(key);
const message = (key:string) => "/chat/messages/"+encode(key);
const messages = (path:string) => get<MessageDto[]|{items:MessageDto[]}>(path).then(arrayOf<MessageDto>);

export function listMyChannels(params?: {
    page?: number;
    pageSize?: number;
}): Promise<ChannelDto[]> {
  return get<ChannelDto[] | {items:ChannelDto[]}>("/chat/channels"+query({page:params?.page ?? 1,pageSize:Math.min(params?.pageSize ?? 100,100)})).then(arrayOf<ChannelDto>);
}

export function getChannelById(channelId: string): Promise<ChannelDto> {
  return get(channel(channelId));
}

export function createChannel(input: {
    name: string;
    description?: string | null;
    isPrivate: boolean;
}): Promise<string> {
  return send("POST","/chat/channels",input);
}

export function updateChannel(input: {
    channelId: string;
    name: string;
    description?: string | null;
    isPrivate: boolean;
}): Promise<void> {
  return send("PUT",channel(input.channelId),input);
}

export function archiveChannel(channelId: string): Promise<void> {
  return send("DELETE",channel(channelId));
}

export function addChannelMembers(channelId: string, userIds: string[]): Promise<void> {
  return send("POST",channel(channelId)+"/members",{channelId,userIds});
}

export function removeChannelMember(channelId: string, userId: string): Promise<void> {
  return send("DELETE",channel(channelId)+"/members/"+encode(userId));
}

export function findOrCreateDm(userIds: string[]): Promise<string> {
  return send("POST","/chat/dms",{userIds});
}

export function markChannelRead(channelId: string, messageId: string): Promise<void> {
  return send("POST",channel(channelId)+"/read",{messageId});
}

export function listChannelMessages(channelId: string, params?: {
    before?: string;
    pageSize?: number;
}): Promise<MessageDto[]> {
  return messages(channel(channelId)+"/messages"+query({pageSize:100,...params}));
}

export function listMessageReplies(parentMessageId: string, params?: {
    before?: string;
    pageSize?: number;
}): Promise<MessageDto[]> {
  return messages(message(parentMessageId)+"/replies"+query({pageSize:50,...params}));
}

export function sendMessage(input: SendMessageInput): Promise<MessageDto> {
  const {channelId,body,parentMessageId=null,attachments=[],idempotencyKey=crypto.randomUUID()} = input;
  return send("POST",channel(channelId)+"/messages",{body,parentMessageId,attachments},{headers:{"Idempotency-Key":idempotencyKey}});
}

export function editMessage(messageId: string, body: string): Promise<void> {
  return send("PUT",message(messageId),{body});
}

export function deleteMessage(messageId: string): Promise<void> {
  return send("DELETE",message(messageId));
}

export function pinMessage(messageId: string): Promise<void> {
  return send("POST",message(messageId)+"/pin");
}

export function unpinMessage(messageId: string): Promise<void> {
  return send("DELETE",message(messageId)+"/pin");
}

export function listPinnedMessages(channelId: string): Promise<MessageDto[]> {
  return messages(channel(channelId)+"/pinned");
}

export function addReaction(messageId: string, emoji: string): Promise<void> {
  return send("POST",message(messageId)+"/reactions",{emoji});
}

export function removeReaction(messageId: string, emoji: string): Promise<void> {
  return send("DELETE",message(messageId)+"/reactions/"+encode(emoji));
}

export function getPresence(userIds: string[]): Promise<PresenceEntry[]> {
  const distinct = Array.from(new Set(userIds.filter(Boolean)));
  return distinct.length ? get("/realtime/presence"+query({userIds:distinct.join(",")})) : Promise.resolve([]);
}

export function searchMessages(params: {
    q: string;
    channelId?: string;
    page?: number;
    pageSize?: number;
}): Promise<MessageDto[]> {
  return messages("/chat/search"+query({page:1,pageSize:50,...params}));
}
