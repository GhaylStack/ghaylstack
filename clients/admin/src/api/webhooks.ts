import type { PagedResponse } from "@/lib/api-types"
import { apiFetch } from "@/lib/api-client"
import { post, segment, search } from "./transport"

export type WebhookSubscriptionDto = {
    id: string;
    url: string;
    events: string[];
    isActive: boolean;
    createdAtUtc: string;
};
export type WebhookDeliveryDto = {
    id: string;
    subscriptionId: string;
    eventType: string;
    httpStatusCode: number;
    success: boolean;
    attemptCount: number;
    attemptedAtUtc: string;
    errorMessage?: string | null;
};
export type CreateWebhookSubscriptionInput = {
    url: string;
    events: string[];
    secret?: string;
};

const subscriptions = "/webhooks/subscriptions"
const endpoint = (id: string) => subscriptions + "/" + segment(id)

export function listWebhookSubscriptions(pageNumber = 1, pageSize = 50, signal?: AbortSignal) {
  return apiFetch<PagedResponse<WebhookSubscriptionDto>>(search(subscriptions, { pageNumber, pageSize }), { signal })
}

export function createWebhookSubscription(input: CreateWebhookSubscriptionInput) {
  const events = Array.from(new Set(input.events.map(tag => tag.trim().toLowerCase()).filter(Boolean)))
  return post<string>(subscriptions, { url: input.url.trim(), events, secret: input.secret?.trim() || null })
}

export const deleteWebhookSubscription = (id: string) => apiFetch<void>(endpoint(id), { method: "DELETE" })
export const testWebhookSubscription = (id: string) => post<{ success: boolean }>(endpoint(id) + "/test")
export function listWebhookDeliveries(subscriptionId: string, pageNumber = 1, pageSize = 25) {
  return apiFetch<PagedResponse<WebhookDeliveryDto>>(search(endpoint(subscriptionId) + "/deliveries", { pageNumber, pageSize }))
}

export const SUGGESTED_EVENT_TYPES: readonly string[] = [
  "tenant.created", "tenant.activation.changed", "user.registered", "user.role.assigned",
  "billing.invoice.issued", "billing.invoice.paid", "billing.subscription.created", "billing.subscription.cancelled",
]
