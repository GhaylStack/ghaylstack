import { Redirect, useLocalSearchParams } from "expo-router";
import { Account } from "../../src/features/account";
import { Chats, Conversation } from "../../src/features/chat";
import { Files } from "../../src/features/files";
import { Inbox } from "../../src/features/inbox";
import { guid, requirements, Status } from "../../src/features/shared";
import { Ticket, Tickets } from "../../src/features/tickets";
import { Feedback, Page, useUI } from "../../src/ui";

const views = {
  tickets: Tickets,
  ticket: Ticket,
  inbox: Inbox,
  files: Files,
  chat: Chats,
  conversation: Conversation,
  account: Account,
};

export default function Section() {
  const { name, id } = useLocalSearchParams<{ name: string; id?: string }>();
  const { t, active, ready, epoch, permissionsLoaded, can } = useUI();
  if (!ready || !active || typeof name !== "string" || !Object.hasOwn(views, name)) {
    return <Redirect href="/" />;
  }
  const key = name as keyof typeof views;
  const detail = key === "ticket" || key === "conversation";
  if (detail && (typeof id !== "string" || !guid.test(id))) return <Redirect href="/" />;
  const title = key === "ticket" ? "tickets" : key === "conversation" ? "chat" : key;
  const View = views[key];
  const requirement = requirements[key];
  return (
    <Page title={t(title)} back key={JSON.stringify([epoch, key, id])}>
      {!permissionsLoaded ? (
        <Feedback loading />
      ) : requirement && !can(requirement) ? (
        <Status text={t("denied")} />
      ) : (
        <View id={id ?? ""} />
      )}
    </Page>
  );
}
