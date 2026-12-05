import assert from "node:assert/strict";
import { readFileSync } from "node:fs";
import { test } from "node:test";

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
