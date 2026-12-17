import test from "node:test";
import assert from "node:assert/strict";
import { inboxDecision, listenForInbox } from "../src/push.ts";

test("wait for restore and authorization, discard signed-out and denied taps", () => {
  assert.equal(inboxDecision(false, false, false, false), "wait");
  assert.equal(inboxDecision(true, false, false, true), "discard");
  assert.equal(inboxDecision(true, true, false, false), "wait");
  assert.equal(inboxDecision(true, true, true, false), "discard");
  assert.equal(inboxDecision(true, true, true, true), "inbox");
});

test("consume cold and live default taps once without forwarding payload data", () => {
  const tap = (identifier, actionIdentifier = "open") => ({
    actionIdentifier,
    notification: {
      request: {
        identifier,
        content: { data: { url: "https://example.invalid", tenant: "other" } },
      },
    },
  });
  let stored = tap("cold"),
    receive,
    removed = false;
  const events = [];
  const stop = listenForInbox(
    {
      DEFAULT_ACTION_IDENTIFIER: "open",
      getLastNotificationResponse: () => stored,
      clearLastNotificationResponse: () => {
        stored = null;
      },
      addNotificationResponseReceivedListener(cb) {
        receive = cb;
        return {
          remove() {
            removed = true;
          },
        };
      },
    },
    (...args) => events.push(args),
  );
  assert.equal(stored, null);
  receive(tap("cold"));
  receive(tap("ignored", "dismiss"));
  stored = tap("newer");
  receive(tap("live"));
  assert.equal(stored.notification.request.identifier, "newer");
  receive(stored);
  stop();
  receive(tap("late"));
  assert.equal(removed, true);
  assert.deepEqual(events, [[], [], []]);
});

test("release the live listener when the native startup read fails", () => {
  let removed = false;
  assert.throws(
    () =>
      listenForInbox(
        {
          DEFAULT_ACTION_IDENTIFIER: "open",
          getLastNotificationResponse() {
            throw new Error("unavailable");
          },
          clearLastNotificationResponse() {},
          addNotificationResponseReceivedListener() {
            return {
              remove() {
                removed = true;
              },
            };
          },
        },
        () => assert.fail(),
      ),
    /unavailable/,
  );
  assert.equal(removed, true);
});
