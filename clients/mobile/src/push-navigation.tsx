import { router } from "expo-router";
import { useEffect, useRef, useState } from "react";
import { api } from "./native";
import { useUI } from "./provider";
import { inboxDecision, listenForInbox } from "./push";
import { ApiError } from "./session";

const projectId = process.env.EXPO_PUBLIC_PUSH_PROJECT_ID?.trim();
export const pushEnabled = Boolean(projectId);

export async function enroll(channelName: string) {
  if (!projectId) throw new Error("Missing push project");
  const scope = api.signal;
  const notifications = await import("expo-notifications");
  if (scope.aborted) return;
  await notifications.setNotificationChannelAsync("default", {
    name: channelName,
    importance: notifications.AndroidImportance.DEFAULT,
  });
  if (scope.aborted) return;
  const permission = await notifications.requestPermissionsAsync();
  if (!permission.granted || scope.aborted) throw new ApiError(403);
  const { data } = await notifications.getExpoPushTokenAsync({ projectId });
  if (!scope.aborted) await api.bindDevice(data);
}

export function PushNavigation() {
  const { ready, active, permissionsLoaded, can, reload, epoch } = useUI();
  const pending = useRef<AbortSignal | null>(null);
  const [tap, changed] = useState(0);
  const allowed = can("Notifications.Inbox.View");

  useEffect(() => {
    if (!pushEnabled) return;
    const initial = api.signal;
    let disposed = false;
    let detach: (() => void) | undefined;
    let unsetHandler: (() => void) | undefined;
    void import("expo-notifications")
      .then((native) => {
        if (disposed) return;
        let readingLast = true;
        native.setNotificationHandler({
          handleNotification: async () => ({
            shouldShowBanner: true,
            shouldShowList: true,
            shouldPlaySound: false,
            shouldSetBadge: false,
          }),
        });
        unsetHandler = () => native.setNotificationHandler(null);
        detach = listenForInbox(native, () => {
          if (disposed) return;
          pending.current = readingLast ? initial : api.signal;
          changed((value) => value + 1);
        });
        readingLast = false;
      })
      .catch(() => {
        unsetHandler?.();
        unsetHandler = undefined;
        // A build without native notification support can still use the inbox.
      });
    return () => {
      disposed = true;
      detach?.();
      unsetHandler?.();
    };
  }, []);

  useEffect(() => {
    if (!pending.current) return;
    const result = pending.current.aborted
      ? "discard"
      : inboxDecision(ready, active, permissionsLoaded, allowed);
    if (result === "wait") return;
    pending.current = null;
    if (result === "inbox" && api.active) {
      reload();
      router.replace({ pathname: "/section/[name]", params: { name: "inbox" } });
    }
  }, [tap, ready, active, permissionsLoaded, allowed, reload, epoch]);

  return null;
}
