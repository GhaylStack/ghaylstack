export type NotificationDto = {
    id: string;
    type: string;
    title: string;
    body?: string | null;
    link?: string | null;
    source: string;
    metadataJson: string;
    readAtUtc?: string | null;
    createdAtUtc: string;
};

import { get, id as encode, params as query, send } from "./http";
import { arrayOf } from "./http";
export function listNotifications(params?: {
    unreadOnly?: boolean;
    page?: number;
    pageSize?: number;
}): Promise<NotificationDto[]> {
  return get<NotificationDto[]|{items:NotificationDto[]}>("/notifications/"+query({page:1,pageSize:30,...params})).then(arrayOf<NotificationDto>);
}

export function getUnreadCount(): Promise<number> {
  return get<number|{count?:number;unreadCount?:number}>("/notifications/unread-count").then(value =>
    typeof value === "number" ? value : value.count ?? value.unreadCount ?? 0);
}

export function markNotificationRead(notificationId: string): Promise<void> {
  return send("POST","/notifications/"+encode(notificationId)+"/read");
}

export function markAllNotificationsRead(): Promise<{
    updated: number;
}> {
  return send("POST","/notifications/read-all");
}
