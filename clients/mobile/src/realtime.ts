import { HubConnectionBuilder, HubConnectionState, LogLevel } from "@microsoft/signalr";
import { useEffect, useRef, useState } from "react";
import { AppState } from "react-native";
import { api } from "./native";

const events = [
  "NotificationCreated",
  "ChatMessageCreated",
  "ChatMessageEdited",
  "ChatMessageDeleted",
  "ChatChannelAdded",
  "ChatChannelRemoved",
  "ChatChannelMemberRemoved",
];

export function useHub(
  enabled: boolean,
  epoch: number,
  channel: string | null,
  refresh: () => Promise<void>,
  reload: () => void,
) {
  const [connected, setConnected] = useState(false);
  const choose = useRef<(id: string | null) => void>(() => {});

  useEffect(() => {
    if (!enabled) return;
    const scope = api.signal;
    let disposed = false;
    let foreground = AppState.currentState === "active";
    let desired: string | null = null;
    let stop = () => {};
    let sync = () => {};

    choose.current = (id) => {
      desired = id;
      sync();
    };

    function launch(resume: boolean) {
      let stale = false;
      let timer: ReturnType<typeof setTimeout> | undefined;
      let joined: string | null = null;
      let membership = Promise.resolve();
      const current = () => !stale && !disposed && foreground && !scope.aborted;
      const hub = new HubConnectionBuilder()
        .withUrl(api.origin + "/realtime/hub", {
          headers: { tenant: api.tenant },
          withCredentials: false,
          accessTokenFactory: async () => {
            if (!current()) throw new Error("Inactive session");
            const token = await api.access();
            if (!current()) throw new Error("Inactive session");
            return token;
          },
        })
        .configureLogging(LogLevel.None)
        .withAutomaticReconnect()
        .build();

      function retry(delay: number) {
        if (!current()) return;
        clearTimeout(timer);
        timer = setTimeout(() => {
          void start();
        }, delay);
      }

      sync = () => {
        membership = membership
          .then(async () => {
            if (!current() || hub.state !== HubConnectionState.Connected || joined === desired)
              return;
            if (joined) await hub.invoke("LeaveChannel", joined);
            joined = null;
            if (!current() || !desired) return;
            const target = desired;
            await hub.invoke("JoinChannel", target);
            joined = target;
          })
          .catch(() => {
            if (current()) void hub.stop().catch(() => {});
          });
      };

      const invalidate = () => {
        if (current()) reload();
      };
      const up = () => {
        if (!current()) return;
        setConnected(true);
        sync();
      };
      const down = () => {
        joined = null;
        if (current()) setConnected(false);
      };

      for (const event of events) hub.on(event, invalidate);
      hub.onreconnecting(down);
      hub.onreconnected(() => {
        up();
        invalidate();
      });
      hub.onclose(() => {
        down();
        retry(3000);
      });

      async function start() {
        if (!current() || hub.state !== HubConnectionState.Disconnected) return;
        try {
          if (resume) {
            await api.access(true);
            if (!current()) return;
            await refresh();
            if (!current()) return;
            reload();
            resume = false;
          }
          await hub.start();
          if (current()) up();
          else await hub.stop();
        } catch {
          down();
          retry(5000);
        }
      }

      stop = () => {
        stale = true;
        clearTimeout(timer);
        for (const event of events) hub.off(event, invalidate);
        setConnected(false);
        void hub.stop().catch(() => {});
      };
      void start();
    }

    if (foreground) launch(false);
    const subscription = AppState.addEventListener("change", (state) => {
      const active = state === "active";
      if (disposed || scope.aborted || foreground === active) return;
      foreground = active;
      if (active) launch(true);
      else stop();
    });
    const dispose = () => {
      if (disposed) return;
      disposed = true;
      subscription.remove();
      choose.current = () => {};
      stop();
    };
    scope.addEventListener("abort", dispose);
    return () => {
      scope.removeEventListener("abort", dispose);
      dispose();
    };
  }, [enabled, epoch, refresh, reload]);

  useEffect(() => {
    choose.current(channel);
  }, [channel, enabled, epoch, refresh, reload]);

  return enabled && connected;
}
