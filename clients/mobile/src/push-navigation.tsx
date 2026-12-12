import { router } from "expo-router";
import { useEffect, useRef, useState } from "react";
import { inboxDecision, listenForInbox } from "./push";
import { useUI } from "./ui";

export function PushNavigation() {
  const u = useUI();
  const [pending, setPending] = useState(0);
  const consumed = useRef(0);
  useEffect(() => {
    if (!process.env.EXPO_PUBLIC_PUSH_PROJECT_ID) return;
    let disposed = false;
    let stop: (() => void) | undefined;
    void import("expo-notifications")
      .then((n) => {
        if (disposed) return;
        n.setNotificationHandler({
          handleNotification: async () => ({
            shouldShowBanner: true,
            shouldShowList: true,
            shouldPlaySound: false,
            shouldSetBadge: false,
          }),
        });
        stop = () => n.setNotificationHandler(null);
        const unsubscribe = listenForInbox(n, () =>
          setPending((count) => count + 1),
        );
        stop = () => {
          unsubscribe();
          n.setNotificationHandler(null);
        };
      })
      .catch(() => {
        stop?.();
        stop = undefined;
        // Optional native delivery may be unavailable. The authenticated inbox still works.
      });
    return () => {
      disposed = true;
      stop?.();
    };
  }, []);
  const decision = inboxDecision(
    u.ready,
    u.active,
    u.permissionsLoaded,
    u.can("Notifications.Inbox.View"),
  );
  const reload = u.reload;
  useEffect(() => {
    if (pending === consumed.current || decision === "wait") return;
    consumed.current = pending;
    if (decision === "inbox") {
      reload();
      router.replace({
        pathname: "/section/[name]",
        params: { name: "inbox" },
      });
    }
  }, [pending, decision, reload]);
  return null;
}
