import { randomUUID } from "expo-crypto";
import { router } from "expo-router";
import { useState } from "react";
import { View } from "react-native";
import { call } from "../native";
import { guid, writeKeys } from "../resources";
import { Button, Row, Txt, useUI } from "../ui";

export { guid };

export const requirements = {
  tickets: "Tickets.View",
  ticket: "Tickets.View",
  inbox: "Notifications.Inbox.View",
  files: "Files.Upload",
  chat: "Chat.Channels.View",
  conversation: "Chat.Channels.View",
  account: "",
} as const;

export function open(name: string, id: string) {
  if ((name === "ticket" || name === "conversation") && guid.test(id)) {
    router.push({ pathname: "/section/[name]", params: { name, id } });
  }
}

export function useWrites() {
  const [attempt] = useState(() => writeKeys(randomUUID));
  return <T,>(method: string, path: string, data?: unknown) =>
    attempt(method, path, data, (key) => call<T>(path, method, data, { "Idempotency-Key": key }));
}

export function Status({ text }: { text: string }) {
  return text ? (
    <View accessibilityLiveRegion="polite" accessibilityRole="alert">
      <Txt>{text}</Txt>
    </View>
  ) : null;
}

export function Empty({ rows }: { rows?: unknown[] }) {
  const { t } = useUI();
  return rows?.length === 0 ? <Txt muted>{t("empty")}</Txt> : null;
}

export function Pager({
  page,
  set,
  more,
}: {
  page: number;
  set: (p: number) => void;
  more: boolean;
}) {
  const { t, lang } = useUI();
  return (
    <Row>
      {page > 1 ? <Button title={t("prev")} onPress={() => set(page - 1)} /> : null}
      {page > 1 || more ? <Txt>{page.toLocaleString(lang)}</Txt> : null}
      {more ? <Button title={t("next")} onPress={() => set(page + 1)} /> : null}
    </Row>
  );
}

export function Timestamp({ raw }: { raw: string }) {
  const { lang } = useUI();
  const date = new Date(raw);
  if (!Number.isFinite(date.getTime())) return null;
  return (
    <Txt muted variant="label">
      {date.toLocaleString(lang)}
    </Txt>
  );
}
