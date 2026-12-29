import assert from "node:assert/strict";
import test from "node:test";
import { display, label } from "../src/labels.ts";
import { listenForInbox, inboxDecision } from "../src/push.ts";
import {
  attachmentId,
  extension,
  guid,
  internalDestination,
  storageAddress,
  tenantLogo,
  uniqueChronological,
  userIds,
  writeKeys,
} from "../src/resources.ts";

function tap(identifier, actionIdentifier = "open") {
  return { actionIdentifier, notification: { request: { identifier } } };
}

function notifications(last) {
  return {
    DEFAULT_ACTION_IDENTIFIER: "open",
    last,
    removed: 0,
    cleared: 0,
    listener: null,
    addNotificationResponseReceivedListener(listener) {
      this.listener = listener;
      return {
        remove: () => {
          this.removed++;
        },
      };
    },
    getLastNotificationResponse() {
      return this.last;
    },
    clearLastNotificationResponse() {
      this.cleared++;
      this.last = null;
    },
  };
}

test("cold and live inbox taps are deduplicated without exposing data", () => {
  const native = notifications(tap("first"));
  let count = 0;
  const stop = listenForInbox(native, (...args) => {
    assert.deepEqual(args, []);
    count++;
  });
  native.listener(tap("first"));
  native.listener(tap("second", "dismiss"));
  native.listener(tap(" "));
  native.listener(tap("second"));
  assert.equal(count, 2);
  assert.equal(native.cleared, 1);
  stop();
  stop();
  native.listener(tap("third"));
  assert.equal(count, 2);
  assert.equal(native.removed, 1);
});

test("a newly arrived tap is preserved if it replaced the one being handled", () => {
  const native = notifications(tap("original"));
  const stop = listenForInbox(native, () => {
    native.last = tap("new");
  });
  assert.equal(native.cleared, 0);
  assert.equal(native.last.notification.request.identifier, "new");
  stop();
});

test("a startup failure detaches and invalidates the installed callback", () => {
  const native = notifications(null);
  native.getLastNotificationResponse = () => {
    throw new Error("unavailable");
  };
  assert.throws(() => listenForInbox(native, assert.fail));
  assert.equal(native.removed, 1);
  native.listener(tap("ignored"));
});

test("inbox decisions wait only for relevant authorization state", () => {
  assert.equal(inboxDecision(false, false, false, false), "wait");
  assert.equal(inboxDecision(true, false, false, false), "discard");
  assert.equal(inboxDecision(true, true, false, true), "wait");
  assert.equal(inboxDecision(true, true, true, false), "discard");
  assert.equal(inboxDecision(true, true, true, true), "inbox");
});

test("internal destinations and attachment references have a closed syntax", () => {
  const id = crypto.randomUUID();
  assert.deepEqual(internalDestination("/tickets/" + id), { name: "ticket", id });
  assert.deepEqual(internalDestination("/chat/" + id + "?messageId=" + crypto.randomUUID()), {
    name: "conversation",
    id,
  });
  for (const raw of [
    "https://example.invalid/tickets/" + id,
    "//tickets/" + id,
    "/chat/no",
    "/chat/" + id + "?messageId=a",
    "/chat/" + id + "?next=x",
    "/tickets/" + id + "#x",
  ]) {
    assert.equal(internalDestination(raw), undefined);
  }
  assert.equal(attachmentId("file-asset:" + id), id);
  assert.equal(attachmentId(" file-asset:" + id), undefined);
  assert.equal(attachmentId("file-asset:" + id + " note"), undefined);
  assert.ok(guid.test(id.toUpperCase()));
  assert.equal(guid.test(id + "/"), false);
});

test("attachment transfer allows signed HTTPS while tenant artwork stays on origin", () => {
  const origin = "https://api.invalid";
  const signed = "https://storage.invalid/x?signature=one%2Ftwo";
  assert.equal(storageAddress(signed, origin, false), signed);
  assert.equal(storageAddress("/objects/x", origin, false), origin + "/objects/x");
  assert.equal(tenantLogo(signed, origin), undefined);
  assert.equal(tenantLogo("/branding/asset", origin), origin + "/branding/asset");
  for (const invalid of [
    "file:///tmp",
    "https://x@y.invalid/object",
    "http://storage.invalid/x",
    "http://127.0.0.1/object",
    "https://example.invalid/x#here",
    "javascript:alert(1)",
    "",
  ]) {
    assert.throws(() => storageAddress(invalid, origin, false));
  }
  assert.equal(storageAddress("http://10.0.2.2/object", origin, true), "http://10.0.2.2/object");
  assert.equal(extension("photo.JPEG"), "JPEG");
  assert.equal(extension("document.12345678"), "12345678");
  for (const raw of ["secret", "archive.123456789", "image.png/", "x.png?y"]) {
    assert.equal(extension(raw), "bin");
  }
});

test("participant validation supports both comma forms and rejects partial entries", () => {
  const a = crypto.randomUUID();
  const b = crypto.randomUUID();
  assert.deepEqual(userIds(" " + a + "، " + b + "," + a.toUpperCase()), [a, b]);
  assert.equal(userIds(""), undefined);
  assert.equal(userIds(a + ",bad"), undefined);
  assert.equal(userIds(a + ","), undefined);
});

test("message rendering deduplicates by id and sorts by UTC instant", () => {
  const latest = { id: "b", createdAtUtc: "2025-03-12T14:00:00Z" };
  const first = { id: "a", createdAtUtc: "2025-03-12T15:00:00+04:00" };
  assert.deepEqual(uniqueChronological([latest, first, latest]), [first, latest]);
});

test("retry keys are specific to method, path and content and retire on success", async () => {
  let counter = 0;
  const run = writeKeys(() => String(++counter));
  const seen = [];
  const failure = async (key) => {
    seen.push(key);
    throw new Error("offline");
  };
  const success = async (key) => {
    seen.push(key);
    return "ok";
  };
  await assert.rejects(run("POST", "/tickets", { value: 1 }, failure));
  await assert.rejects(run("POST", "/tickets", { value: 2 }, failure));
  await assert.rejects(run("PUT", "/tickets", { value: 1 }, failure));
  await assert.rejects(run("POST", "/other", { value: 1 }, failure));
  assert.equal(await run("POST", "/tickets", { value: 1 }, success), "ok");
  await run("POST", "/tickets", { value: 1 }, success);
  assert.deepEqual(seen, ["1", "2", "3", "4", "1", "5"]);
});

test("session recovery and enums are bilingual and unknown server values stay visible", () => {
  for (const lang of ["ar", "en"]) {
    assert.notEqual(label(lang, "retryRestore"), label(lang, "retry"));
    assert.notEqual(label(lang, "signInAgain"), label(lang, "restoreFailed"));
    assert.equal(display(lang, "InProgress"), label(lang, "inprogress"));
    assert.equal(display(lang, "DirectMessage"), label(lang, "directmessage"));
    assert.equal(display(lang, "Unexpected"), "Unexpected");
    assert.equal(display(lang, "__proto__"), "__proto__");
  }
  assert.match(label("ar", "restoreFailed"), /[\u0600-\u06ff]/);
  assert.equal(label("en", "retryRestore"), "Retry session restore");
});
