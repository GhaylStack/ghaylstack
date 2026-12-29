import assert from "node:assert/strict";
import { spawnSync } from "node:child_process";
import test from "node:test";

function configure(settings = {}) {
  const url = new URL("../app.config.ts", import.meta.url).href;
  const source =
    "import config from " + JSON.stringify(url) + ";process.stdout.write(JSON.stringify(config));";
  return spawnSync(process.execPath, ["--input-type=module", "--eval", source], {
    env: settings,
    encoding: "utf8",
    windowsHide: true,
  });
}

function config(settings) {
  const result = configure(settings);
  assert.equal(result.status, 0, result.stderr);
  return JSON.parse(result.stdout);
}

test("mobile configuration derives a portable identity and disables optional push by default", () => {
  const app = config();
  const key = app.name.toLowerCase().replace(/[^a-z0-9]/g, "");
  const id = "com.example." + (/^[a-z]/.test(key) ? key : "app" + key);
  assert.equal(app.version, "1.0.0");
  assert.equal(app.slug, key + "-mobile");
  assert.equal(app.scheme, key + "mobile");
  assert.equal(app.ios.bundleIdentifier, id);
  assert.equal(app.android.package, id);
  assert.equal(app.android.googleServicesFile, undefined);
  assert.equal(app.ios.supportsTablet, true);
  assert.equal(app.userInterfaceStyle, "automatic");
  assert.equal(app.plugins.includes("expo-notifications"), false);
  const [, picker] = app.plugins.find((item) => item[0] === "expo-image-picker");
  assert.equal(picker.microphonePermission, false);
  assert.equal(picker.cameraPermission, false);
  const [, language] = app.plugins.find((item) => item[0] === "expo-localization");
  assert.deepEqual(language.supportedLocales, ["ar", "en"]);
  assert.equal(language.supportsRTL, true);
});

test("deployment choices are independent of the display name", () => {
  const app = config({
    MOBILE_APP_NAME: "Example",
    MOBILE_ANDROID_ID: "org.example.android1",
    MOBILE_BUNDLE_ID: "org.example.ios",
    MOBILE_GOOGLE_SERVICES_FILE: "./services.json",
    EXPO_PUBLIC_PUSH_PROJECT_ID: crypto.randomUUID(),
  });
  assert.equal(app.name, "Example");
  assert.equal(app.ios.bundleIdentifier, "org.example.ios");
  assert.equal(app.android.package, "org.example.android1");
  assert.equal(app.android.googleServicesFile, "./services.json");
  assert.ok(app.plugins.includes("expo-notifications"));
});

test("deployment rejects malformed identifiers on either platform", () => {
  for (const [key, value] of [
    ["MOBILE_ANDROID_ID", "example"],
    ["MOBILE_BUNDLE_ID", "org.7example"],
    ["MOBILE_ANDROID_ID", "org.broken-id"],
    ["MOBILE_BUNDLE_ID", "org.Example"],
  ]) {
    const result = configure({ [key]: value });
    assert.notEqual(result.status, 0);
    assert.match(result.stderr, /Invalid application identifier/);
  }
});
