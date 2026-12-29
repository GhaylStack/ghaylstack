import type { ExpoConfig } from "expo/config";

const product = "GhaylStack";
const key = product.toLowerCase().replace(/[^a-z0-9]/g, "");
const identity = "com.example." + (/^[a-z]/.test(key) ? key : "app" + key);
const assets = "./assets/";

function identifier(value: string | undefined) {
  const id = value ?? identity;
  if (!/^[a-z][a-z0-9]*(?:\.[a-z][a-z0-9]*)+$/.test(id)) {
    throw new Error("Invalid application identifier");
  }
  return id;
}

const config: ExpoConfig = {
  name: process.env.MOBILE_APP_NAME?.trim() || product,
  slug: key + "-mobile",
  scheme: key + "mobile",
  version: "1.0.0",
  userInterfaceStyle: "automatic",
  icon: assets + "app-icon-dark-1024.png",
  ios: {
    supportsTablet: true,
    bundleIdentifier: identifier(process.env.MOBILE_BUNDLE_ID),
  },
  android: {
    package: identifier(process.env.MOBILE_ANDROID_ID),
    ...(process.env.MOBILE_GOOGLE_SERVICES_FILE
      ? { googleServicesFile: process.env.MOBILE_GOOGLE_SERVICES_FILE }
      : {}),
    adaptiveIcon: {
      foregroundImage: assets + "android-adaptive-foreground-432.png",
      backgroundColor: "#081A31",
    },
    blockedPermissions: ["android.permission.RECORD_AUDIO", "android.permission.CAMERA"],
  },
  plugins: [
    "expo-router",
    "expo-secure-store",
    "expo-font",
    [
      "expo-splash-screen",
      {
        image: assets + "brand.png",
        imageWidth: 132,
        backgroundColor: "#F8FAFC",
        dark: { backgroundColor: "#0F172A" },
      },
    ],
    ["expo-localization", { supportsRTL: true, supportedLocales: ["ar", "en"] }],
    [
      "expo-image-picker",
      {
        photosPermission: "Select a photo to attach · اختر صورة لإرفاقها",
        cameraPermission: false,
        microphonePermission: false,
      },
    ],
    "expo-document-picker",
    ...(process.env.EXPO_PUBLIC_PUSH_PROJECT_ID?.trim() ? ["expo-notifications"] : []),
  ],
};

export default config;
