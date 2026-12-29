import { useState } from "react";
import { api, call } from "../native";
import { internalDestination } from "../resources";
import { Button, Card, Feedback, Row, Txt, useAction, useData, useUI } from "../ui";
import { Empty, guid, open, Pager, requirements, Status } from "./shared";

type Notice = {
  id: string;
  title: string;
  body?: string;
  readAtUtc?: string;
  link?: string;
};

export function Inbox({ compact = false }: { compact?: boolean; id?: string }) {
  const { t, can, reload } = useUI();
  const [page, setPage] = useState(1);
  const [unread, filter] = useState(false);
  const { run, busy, message, setMessage } = useAction();
  const query = "?page=" + page + "&pageSize=" + (compact ? 3 : 20) + "&unreadOnly=" + unread;
  const { value, error, denied } = useData<Notice[]>("/notifications/" + query);

  async function mark(id: string) {
    await call("/notifications/" + encodeURIComponent(id) + "/read", "POST");
    setMessage(t("saved"));
    reload();
  }

  function select(onlyUnread: boolean) {
    filter(onlyUnread);
    setPage(1);
    setMessage("");
  }

  return (
    <>
      {!compact ? (
        <Row>
          <Button title={t("all")} primary={!unread} onPress={() => select(false)} />
          <Button title={t("unread")} primary={unread} onPress={() => select(true)} />
        </Row>
      ) : null}
      <Feedback error={error} denied={denied} loading={!value || busy} />
      <Status text={message} />
      <Empty rows={value} />
      {value?.map((item) => {
        const destination = internalDestination(item.link);
        const target = destination?.name === "ticket" ? "ticket" : "conversation";
        const readable =
          !item.readAtUtc && guid.test(item.id) && can("Notifications.Inbox.MarkRead");
        return (
          <Card key={item.id}>
            {!item.readAtUtc ? <Txt variant="label">{t("unread")}</Txt> : null}
            <Txt variant="heading">{item.title}</Txt>
            {item.body ? <Txt>{item.body}</Txt> : null}
            <Row>
              {readable ? (
                <Button
                  title={t("read")}
                  disabled={busy}
                  onPress={() => run(() => mark(item.id))}
                />
              ) : null}
              {destination && can(requirements[target]) ? (
                <Button
                  title={t("link")}
                  disabled={busy}
                  onPress={() =>
                    run(async () => {
                      const scope = api.signal;
                      const root = target === "ticket" ? "/tickets/" : "/chat/channels/";
                      await call(root + destination.id);
                      if (!scope.aborted) open(target, destination.id);
                    })
                  }
                />
              ) : null}
            </Row>
          </Card>
        );
      })}
      {!compact ? <Pager page={page} set={setPage} more={value?.length === 20} /> : null}
    </>
  );
}
