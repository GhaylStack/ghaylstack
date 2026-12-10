type Tap = {
  actionIdentifier: string;
  notification: { request: { identifier: string } };
};

// A push is only a wake-up signal. Never interpret its payload as a route,
// tenant, account or permission. Fetch the current inbox from the server.
export function listenForInbox(
  native: {
    DEFAULT_ACTION_IDENTIFIER: string;
    getLastNotificationResponse(): Tap | null;
    clearLastNotificationResponse(): void;
    addNotificationResponseReceivedListener(cb: (tap: Tap) => void): {
      remove(): void;
    };
  },
  open: () => void,
) {
  let last: string | undefined;
  let live = true;
  function receive(tap: Tap | null) {
    if (
      !live ||
      !tap ||
      tap.actionIdentifier !== native.DEFAULT_ACTION_IDENTIFIER
    )
      return;
    const id = tap.notification.request.identifier;
    if (!id || id === last) return;
    last = id;
    if (
      native.getLastNotificationResponse()?.notification.request.identifier ===
      id
    )
      native.clearLastNotificationResponse();
    open();
  }
  const subscription = native.addNotificationResponseReceivedListener(receive);
  try {
    receive(native.getLastNotificationResponse());
  } catch (error) {
    subscription.remove();
    throw error;
  }
  return () => {
    live = false;
    subscription.remove();
  };
}

export function inboxDecision(
  ready: boolean,
  active: boolean,
  loaded: boolean,
  allowed: boolean,
) {
  if (!ready) return "wait";
  if (!active) return "discard";
  if (!loaded) return "wait";
  return allowed ? "inbox" : "discard";
}
