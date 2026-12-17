import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";
import { label } from "../src/labels.ts";

const read = (name) => readFileSync(new URL(name, import.meta.url), "utf8");

test("mobile settings offer Arabic and English only", () => {
  const account = read("../src/features/account.tsx");
  const labels = read("../src/labels.ts");
  const ui = read("../src/ui.tsx");

  assert.match(labels, /export type Language = "ar" \| "en";/);
  assert.doesNotMatch(labels, /Português|Portuguese|\["pt"/i);
  assert.doesNotMatch(account, /Português|\["pt"/i);
  assert.match(account, /\["ar", "العربية"\]/);
  assert.match(account, /\["en", "English"\]/);
  assert.match(ui, /\["ar", "en"\]\.includes/);
  assert.doesNotMatch(ui, /code === "pt"/);
});

test("session recovery explains both retry and sign-in in each language", () => {
  for (const key of ["restoreFailed", "retryRestore", "signInAgain"]) {
    assert.match(label("ar", key), /\p{Script=Arabic}/u);
    assert.match(label("en", key), /[A-Za-z]/);
  }
  assert.notEqual(label("ar", "retryRestore"), label("ar", "retry"));
  assert.notEqual(label("en", "retryRestore"), label("en", "retry"));
});
