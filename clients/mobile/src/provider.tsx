import { useFonts } from "expo-font";
import { getLocales } from "expo-localization";
import * as SecureStore from "expo-secure-store";
import React, { createContext, useCallback, useContext, useEffect, useRef, useState } from "react";
import { useColorScheme } from "react-native";
import { type Label, type Language, label } from "./labels";
import { api, call } from "./native";
import { useHub } from "./realtime";
import { guid } from "./resources";
import { selectTenantMark } from "./tenant-mark";
import { refreshRejected } from "./session";

type Mode = "system" | "dark" | "light";
type Preferences = { lang: Language; mode: Mode };
type Profile = { firstName?: string; lastName?: string; email?: string; userName?: string };
type Palette = { background?: string; surface?: string; primary?: string };
type Theme = {
  lightPalette?: Palette;
  darkPalette?: Palette;
  brandAssets?: { logoUrl?: string | null; logoDarkUrl?: string | null } | null;
};
type Identity = {
  permissions: string[];
  permissionsLoaded: boolean;
  profile: Profile;
  theme?: Theme;
  failed: boolean;
};

const initial: Identity = { permissions: [], permissionsLoaded: false, profile: {}, failed: false };
const key = "mobile.prefs";
const defaults: Preferences = {
  lang: getLocales()[0]?.languageCode === "ar" ? "ar" : "en",
  mode: "system",
};

async function readPreferences(): Promise<Preferences> {
  try {
    const raw = await SecureStore.getItemAsync(key);
    if (raw) {
      const record = JSON.parse(raw);
      return {
        lang: record.lang === "ar" || record.lang === "en" ? record.lang : defaults.lang,
        mode: ["system", "dark", "light"].includes(record.mode) ? record.mode : defaults.mode,
      };
    }
  } catch {
    // Device settings are also the fallback after an interrupted preference write.
  }
  return defaults;
}

function color(value: string | undefined, fallback: string) {
  return typeof value === "string" && /^#[0-9a-f]{6}$/i.test(value) ? value : fallback;
}

export function foreground(background: string) {
  const [red, green, blue] = [1, 3, 5].map((index) => {
    const channel = parseInt(background.slice(index, index + 2), 16) / 255;
    return channel <= 0.04045 ? channel / 12.92 : ((channel + 0.055) / 1.055) ** 2.4;
  });
  return 0.2126 * red + 0.7152 * green + 0.0722 * blue > 0.179 ? "#000000" : "#FFFFFF";
}

function useApplication() {
  const device = useColorScheme();
  const [fontReady, fontError] = useFonts({
    Tajawal: require("../assets/Tajawal-Regular.ttf"),
    TajawalBold: require("../assets/Tajawal-Bold.ttf"),
  });
  const [settings, setSettings] = useState(defaults);
  const [epoch, setEpoch] = useState(0);
  const [active, setActive] = useState(api.active);
  const [ready, setReady] = useState(false);
  const [failure, setFailure] = useState<"restoreFailed" | "signInAgain" | null>(null);
  const [identity, setIdentity] = useState(initial);
  const [channel, setChannel] = useState<string | null>(null);
  const [revision, setRevision] = useState(0);
  const [preferenceError, setPreferenceError] = useState(false);
  const preferenceQueue = useRef(Promise.resolve());
  const starting = useRef<Promise<void> | null>(null);
  const ending = useRef(false);
  const profileVersion = useRef(0);

  const reload = useCallback(() => setRevision((value) => value + 1), []);
  const join = useCallback((id: string | null) => setChannel(id && guid.test(id) ? id : null), []);
  const prefs = useCallback((lang: Language, mode: Mode) => {
    api.setLanguage(lang);
    setSettings({ lang, mode });
    preferenceQueue.current = preferenceQueue.current
      .then(() => SecureStore.setItemAsync(key, JSON.stringify({ lang, mode })))
      .then(() => setPreferenceError(false))
      .catch(() => setPreferenceError(true));
  }, []);

  const startup = useCallback(() => {
    if (starting.current) return starting.current;
    const restore = async () => {
      setReady(false);
      setFailure(null);
      try {
        await api.restore();
      } catch (error) {
        setFailure(refreshRejected(error) ? "signInAgain" : "restoreFailed");
      } finally {
        setActive(api.active);
        setReady(true);
        starting.current = null;
      }
    };
    starting.current = restore();
    return starting.current;
  }, []);

  const signOut = useCallback(async () => {
    ending.current = true;
    try {
      await api.logout();
    } finally {
      ending.current = false;
    }
  }, []);

  const refresh = useCallback(async () => {
    if (!api.active) return;
    const scope = api.signal;
    const sequence = ++profileVersion.current;
    const current = () => !scope.aborted && sequence === profileVersion.current;
    const [person, rights] = await Promise.allSettled([
      call<Profile>("/identity/profile"),
      call<string[]>("/identity/permissions"),
    ]);
    if (!current()) return;
    const permissions =
      rights.status === "fulfilled" && Array.isArray(rights.value)
        ? rights.value.filter((value) => typeof value === "string")
        : [];
    const state: Identity = {
      profile: person.status === "fulfilled" ? (person.value ?? {}) : {},
      permissions,
      permissionsLoaded: true,
      failed:
        person.status === "rejected" ||
        rights.status === "rejected" ||
        !Array.isArray(rights.value),
    };
    setIdentity(state);
    if (permissions.includes("Permissions.Tenants.ViewTheme")) {
      try {
        const theme = await call<Theme>("/tenants/theme");
        if (current()) setIdentity({ ...state, theme });
      } catch {
        if (current()) setIdentity({ ...state, failed: true });
      }
    }
  }, []);

  const invalidate = useCallback(() => {
    profileVersion.current++;
  }, []);
  useEffect(() => {
    let live = true;
    api.changed = () => {
      invalidate();
      setIdentity(initial);
      setChannel(null);
      setRevision(0);
      setEpoch((value) => value + 1);
      setActive(api.active);
      setFailure(api.active || ending.current ? null : "signInAgain");
      if (api.active) void refresh();
    };
    void readPreferences().then((value) => {
      if (!live) return;
      setSettings(value);
      api.setLanguage(value.lang);
      if (api.active) void refresh();
      void startup();
    });
    return () => {
      live = false;
      api.changed = () => {};
      invalidate();
    };
  }, [startup, refresh, invalidate]);

  const connected = useHub(ready && active, epoch, channel, refresh, reload);
  const { lang, mode } = settings;
  const dark = mode === "system" ? device === "dark" : mode === "dark";
  const rtl = lang === "ar";
  const { profile, permissions, permissionsLoaded, theme, failed } = identity;
  const palette = dark ? theme?.darkPalette : theme?.lightPalette;
  const bg = color(palette?.background, dark ? "#0F172A" : "#F8FAFC");
  const card = color(palette?.surface, dark ? "#182438" : "#FFFFFF");
  const accent = color(palette?.primary, dark ? "#82ADFF" : "#2563EB");
  const logo = selectTenantMark(theme, dark, api.origin);
  const ink = foreground(card);
  return {
    lang,
    mode,
    prefs,
    dark,
    rtl,
    epoch,
    revision,
    connected,
    join,
    reload,
    profile,
    permissions,
    permissionsLoaded,
    ready: ready && (fontReady || Boolean(fontError)),
    failure,
    startup,
    active,
    fontReady,
    refresh,
    failed,
    preferenceError,
    signOut,
    t: (key: Label) => label(lang, key),
    logo,
    can: (permission: string) =>
      active && permissionsLoaded && permissions.includes("Permissions." + permission),
    bg,
    card,
    accent,
    ink,
    muted: ink + "C9",
  };
}

const UI = createContext<ReturnType<typeof useApplication> | null>(null);

export function Provider({ children }: { children: React.ReactNode }) {
  const value = useApplication();
  return <UI.Provider value={value}>{children}</UI.Provider>;
}

export const useUI = () => {
  const value = useContext(UI);
  if (!value) throw new Error("Missing mobile UI provider");
  return value;
};
