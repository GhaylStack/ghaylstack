import { apiFetch } from "@/lib/api-client"
import { post, segment, search } from "./transport"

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

const endpoint = "/notifications/"
export function listNotifications(params: { unreadOnly?: boolean, page?: number, pageSize?: number } = {}) {
  return apiFetch<NotificationDto[]>(search(endpoint, params))
}

export async function getUnreadCount(): Promise<number> {
  const data = await apiFetch<number | { count: number }>(endpoint + "unread-count")
  return typeof data === "number" ? data : data.count
}

export const markNotificationRead = (id: string) => post<void>(endpoint + segment(id) + "/read")
export const markAllNotificationsRead = () => post<{ updated: number }>(endpoint + "read-all")
