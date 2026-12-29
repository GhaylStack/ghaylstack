type Tap = {
  actionIdentifier: string;
  notification: { request: { identifier: string } };
};

type Responses = {
  DEFAULT_ACTION_IDENTIFIER: string;
  getLastNotificationResponse(): Tap | null;
  clearLastNotificationResponse(): void;
  addNotificationResponseReceivedListener(cb: (tap: Tap) => void): { remove(): void };
};

// Retain the request identifier solely for duplicate suppression. No push payload
// enters application state or participates in route selection.
export function listenForInbox(native: Responses, open: () => void): () => void {
  let disposed = false;
  let last = "";

  function handle(tap: Tap | null) {
    if (disposed || !tap || tap.actionIdentifier !== native.DEFAULT_ACTION_IDENTIFIER) return;
    const id = tap.notification?.request?.identifier;
    if (!id?.trim() || id === last) return;
    last = id;
    open();
    if (disposed) return;
    const pending = native.getLastNotificationResponse();
    if (
      pending?.actionIdentifier === native.DEFAULT_ACTION_IDENTIFIER &&
      pending.notification.request.identifier === id
    ) {
      native.clearLastNotificationResponse();
    }
  }

  const listener = native.addNotificationResponseReceivedListener(handle);
  function detach() {
    if (disposed) return;
    disposed = true;
    listener.remove();
  }
  try {
    handle(native.getLastNotificationResponse());
    return detach;
  } catch (error) {
    detach();
    throw error;
  }
}

export function inboxDecision(
  ready: boolean,
  active: boolean,
  loaded: boolean,
  allowed: boolean,
): "wait" | "discard" | "inbox" {
  if (!ready) return "wait";
  if (!active) return "discard";
  if (!loaded) return "wait";
  return allowed ? "inbox" : "discard";
}
