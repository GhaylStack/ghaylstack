import Constants from "expo-constants";
import { Image } from "expo-image";
import { router, useFocusEffect } from "expo-router";
import React, { createContext, useCallback, useContext, useEffect, useRef, useState } from "react";
import {
  ActivityIndicator,
  KeyboardAvoidingView,
  Platform,
  Pressable,
  ScrollView,
  Text,
  TextInput,
  type TextInputProps,
  View,
  useWindowDimensions,
} from "react-native";
import { SafeAreaView } from "react-native-safe-area-context";
import type { Language } from "./labels";
import { api, call } from "./native";
import { foreground, useUI } from "./provider";
import { ApiError } from "./session";

export { Provider, useUI } from "./provider";

export function supportedLanguages(options: readonly (readonly [string, string])[]) {
  return options.filter((option): option is readonly [Language, string] => {
    const [code] = option;
    return ["ar", "en"].includes(code);
  });
}

const textStyles = {
  body: { fontFamily: "Tajawal", fontSize: 17 },
  label: { fontFamily: "Tajawal", fontSize: 15 },
  heading: { fontFamily: "TajawalBold", fontSize: 22 },
  title: { fontFamily: "TajawalBold", fontSize: 27 },
} as const;

const navigationIcons = {
  tickets: require("../assets/navigation/tickets.svg"),
  inbox: require("../assets/navigation/inbox.svg"),
  files: require("../assets/navigation/files.svg"),
  chat: require("../assets/navigation/chat.svg"),
  account: require("../assets/navigation/account.svg"),
  back: require("../assets/navigation/back.svg"),
};

const Canvas = createContext<string | undefined>(undefined);

function useType(variant: keyof typeof textStyles) {
  const { rtl, fontReady } = useUI();
  const font = textStyles[variant];
  return {
    fontFamily: fontReady ? font.fontFamily : undefined,
    fontSize: font.fontSize,
    fontWeight: (!fontReady && variant !== "body" && variant !== "label" ? "700" : undefined) as
      "700" | undefined,
    writingDirection: rtl ? ("rtl" as const) : ("ltr" as const),
    textAlign: rtl ? ("right" as const) : ("left" as const),
  };
}

export function Txt({
  children,
  variant = "body",
  muted,
}: {
  children: React.ReactNode;
  variant?: keyof typeof textStyles;
  muted?: boolean;
}) {
  const { bg } = useUI();
  const color = foreground(useContext(Canvas) ?? bg);
  return (
    <Text
      accessibilityRole={variant === "heading" || variant === "title" ? "header" : undefined}
      style={[useType(variant), { color: muted ? color + "CF" : color, flexShrink: 1 }]}
    >
      {children}
    </Text>
  );
}

export function Button({
  title,
  onPress,
  disabled,
  primary,
  icon,
  expand,
}: {
  title: string;
  onPress: () => void;
  disabled?: boolean;
  primary?: boolean;
  expand?: boolean;
  icon?: keyof typeof navigationIcons;
}) {
  const { rtl, card, accent } = useUI();
  const backgroundColor = primary ? accent : card;
  const color = foreground(backgroundColor);
  const type = useType("body");
  return (
    <Pressable
      onPress={onPress}
      disabled={disabled}
      accessibilityRole="button"
      accessibilityLabel={title}
      accessibilityState={{ disabled: Boolean(disabled) }}
      style={({ pressed }) => ({
        flexDirection: "row",
        justifyContent: icon && expand ? "flex-start" : "center",
        alignItems: "center",
        minWidth: 48,
        minHeight: 48,
        maxWidth: "100%",
        flexShrink: 1,
        flexGrow: expand ? 1 : 0,
        flexBasis: expand ? 160 : undefined,
        backgroundColor,
        borderRadius: 14,
        borderWidth: 1,
        borderColor: primary ? accent : color + "36",
        paddingHorizontal: 15,
        paddingVertical: 12,
        gap: 10,
        opacity: disabled ? 0.48 : pressed ? 0.74 : 1,
      })}
    >
      {icon ? (
        <Image
          accessible={false}
          source={navigationIcons[icon]}
          tintColor={color}
          contentFit="contain"
          style={{
            width: 23,
            height: 23,
            transform: [{ scaleX: rtl && icon === "back" ? -1 : 1 }],
          }}
        />
      ) : null}
      <Text style={[type, { color, flexShrink: 1 }]}>{title}</Text>
    </Pressable>
  );
}

export function Field({ title, ...props }: TextInputProps & { title: string }) {
  const { card, ink, muted, accent } = useUI();
  const [focused, setFocused] = useState(false);
  return (
    <View style={{ gap: 5 }}>
      <Txt variant="label">{title}</Txt>
      <TextInput
        autoCapitalize="none"
        placeholderTextColor={muted}
        {...props}
        accessibilityLabel={title}
        onFocus={(event) => {
          setFocused(true);
          props.onFocus?.(event);
        }}
        onBlur={(event) => {
          setFocused(false);
          props.onBlur?.(event);
        }}
        style={[
          useType("body"),
          {
            backgroundColor: card,
            color: ink,
            borderWidth: 1.5,
            borderRadius: 12,
            borderColor: focused ? accent : ink + "66",
            paddingHorizontal: 14,
            paddingVertical: 12,
            minHeight: props.multiline ? 100 : 50,
            textAlignVertical: props.multiline ? "top" : "center",
          },
          props.style,
        ]}
      />
    </View>
  );
}

export function Row({ children }: { children: React.ReactNode }) {
  return (
    <View style={{ flexDirection: "row", flexWrap: "wrap", alignItems: "center", gap: 10 }}>
      {children}
    </View>
  );
}

export function Card({ children }: { children: React.ReactNode }) {
  const { card, ink } = useUI();
  return (
    <Canvas.Provider value={card}>
      <View
        style={{
          backgroundColor: card,
          borderColor: ink + "1F",
          borderWidth: 1,
          gap: 14,
          padding: 18,
          borderRadius: 20,
        }}
      >
        {children}
      </View>
    </Canvas.Provider>
  );
}

function Mark() {
  const { logo } = useUI();
  const [failed, setFailed] = useState<string>();
  return (
    <Image
      source={logo && failed !== logo ? { uri: logo } : require("../assets/brand.png")}
      onError={() => setFailed(logo)}
      accessible
      accessibilityLabel={Constants.expoConfig?.name ?? "GhaylStack"}
      cachePolicy="none"
      recyclingKey={logo ?? "app"}
      contentFit="contain"
      style={{ width: 54, height: 54 }}
    />
  );
}

export function Page({
  title,
  children,
  back,
}: {
  title: string;
  children: React.ReactNode;
  back?: boolean;
}) {
  const { width } = useWindowDimensions();
  const { bg, rtl, t, epoch, failed, active, refresh, reload } = useUI();
  return (
    <SafeAreaView style={{ flex: 1, backgroundColor: bg, direction: rtl ? "rtl" : "ltr" }}>
      <KeyboardAvoidingView
        style={{ flex: 1 }}
        behavior={Platform.OS === "ios" ? "padding" : undefined}
      >
        <ScrollView
          keyboardShouldPersistTaps="handled"
          contentContainerStyle={{
            alignSelf: "center",
            width: "100%",
            maxWidth: width >= 720 ? 760 : 560,
            paddingHorizontal: width >= 720 ? 30 : 18,
            paddingTop: 18,
            paddingBottom: 40,
            gap: 16,
          }}
        >
          <Row>
            {back ? (
              <Button
                title={t("back")}
                icon="back"
                onPress={() => (router.canGoBack() ? router.back() : router.replace("/"))}
              />
            ) : (
              <Mark key={epoch} />
            )}
            <Txt variant="title">{title}</Txt>
          </Row>
          {active && failed ? (
            <Card>
              <Txt>{t("error")}</Txt>
              <Button
                title={t("retry")}
                onPress={() => {
                  void refresh();
                  reload();
                }}
              />
            </Card>
          ) : null}
          {children}
        </ScrollView>
      </KeyboardAvoidingView>
    </SafeAreaView>
  );
}

export function useAction() {
  const { t } = useUI();
  const [busy, setBusy] = useState(false);
  const [message, setMessage] = useState("");
  const locked = useRef(false);
  const mounted = useRef(false);
  useEffect(() => {
    mounted.current = true;
    return () => {
      mounted.current = false;
    };
  }, []);

  async function run(fn: () => Promise<unknown>) {
    if (locked.current) return;
    locked.current = true;
    setBusy(true);
    setMessage("");
    try {
      await fn();
    } catch (error) {
      if (mounted.current) {
        const denied = error instanceof ApiError && [401, 403, 404].includes(error.status);
        setMessage(t(denied ? "denied" : "error"));
      }
    } finally {
      locked.current = false;
      if (mounted.current) setBusy(false);
    }
  }

  return { run, busy, message, setMessage };
}

type Data<T> = { key: string; revision: number; value?: T; error: boolean; denied?: boolean };
export function useData<T>(
  path: string,
): Data<T> | { value: undefined; error: boolean; denied?: boolean } {
  const { epoch, revision, active, permissionsLoaded, lang } = useUI();
  // A same-resource invalidation must not unmount the picker or draft form
  // while returning from another native activity.
  const key = JSON.stringify([epoch, lang, path]);
  const [state, set] = useState<Data<T>>();
  const enabled = Boolean(path && active && permissionsLoaded);
  useFocusEffect(
    useCallback(() => {
      if (!enabled) return;
      const signal = api.signal;
      let current = true;
      void call<T>(path).then(
        (value) => {
          if (current && !signal.aborted) set({ key, revision, value, error: value == null });
        },
        (error) => {
          const denied = error instanceof ApiError && [401, 403, 404].includes(error.status);
          if (current && !signal.aborted) set({ key, revision, error: true, denied });
        },
      );
      return () => {
        current = false;
      };
    }, [key, path, enabled, revision]),
  );
  return enabled && state?.key === key ? state : { value: undefined, error: false };
}

export function Feedback({
  error,
  loading,
  denied,
}: {
  error?: boolean;
  loading?: boolean;
  denied?: boolean;
}) {
  const { t, accent, reload } = useUI();
  if (error) {
    return (
      <View accessibilityLiveRegion="polite" style={{ gap: 8 }}>
        <Txt>{t(denied ? "denied" : "error")}</Txt>
        <Button title={t("retry")} onPress={reload} />
      </View>
    );
  }
  if (loading) {
    return (
      <Row>
        <ActivityIndicator accessible={false} color={accent} />
        <Txt>{t("loading")}</Txt>
      </Row>
    );
  }
  return null;
}
