import { useFocusEffect } from "expo-router";
import { useCallback, useState } from "react";
import { display } from "../labels";
import { api, call, inlineAddress } from "../native";
import { uniqueChronological, userIds } from "../resources";
import { Button, Card, Feedback, Field, Row, Txt, useAction, useData, useUI } from "../ui";
import { OpenFile, Picker } from "./files";
import { Empty, guid, open, Pager, Status, Timestamp, useWrites } from "./shared";

type Channel = {
  id: string;
  type: string;
  name?: string;
  unreadCount: number;
  members: { userId: string }[];
};
type Person = { id: string; userName: string };
type Message = {
  id: string;
  createdAtUtc: string;
  authorUserId: string;
  body?: string;
  attachments: { id: string; fileAssetId?: string; originalFileName: string }[];
};
type Attachment = {
  fileAssetId: string;
  fileName: string;
  contentType: string;
  sizeBytes: number;
  url: string;
};

function Connection() {
  const { t, connected } = useUI();
  return (
    <Txt muted variant="label">
      {t(connected ? "online" : "offline")}
    </Txt>
  );
}

function Heading({ item }: { item: Channel }) {
  const { t, lang } = useUI();
  const name =
    item.name?.trim() || item.members.map((m) => m.userId).join(lang === "ar" ? "، " : ", ");
  return (
    <>
      <Txt variant="heading">{name || display(lang, item.type)}</Txt>
      <Txt muted>
        {display(lang, item.type)} · {t("unread")} {item.unreadCount.toLocaleString(lang)}
      </Txt>
    </>
  );
}

function StartConversation() {
  const { can, t, reload } = useUI();
  const [search, setSearch] = useState("");
  const [participants, setParticipants] = useState("");
  const { busy, run, message } = useAction();
  const ids = userIds(participants);
  const lookup = can("Users.View");
  const query =
    lookup && search.trim()
      ? "/identity/users/search?PageSize=8&IsActive=true&Search=" +
        encodeURIComponent(search.trim())
      : "";
  const { value, error, denied } = useData<{ items: Person[] }>(query);

  function add(id: string) {
    if (!guid.test(id)) return;
    const entries = participants
      .split(/[,،]/)
      .map((entry) => entry.trim())
      .filter(Boolean);
    if (!entries.some((entry) => entry.toLowerCase() === id.toLowerCase())) {
      setParticipants([...entries, id].join(", "));
    }
    setSearch("");
  }

  async function begin() {
    if (!ids) return;
    const scope = api.signal;
    const id = await call<string>("/chat/dms", "POST", { userIds: ids });
    if (scope.aborted) return;
    if (!guid.test(id)) throw new Error("Invalid channel");
    setParticipants("");
    setSearch("");
    reload();
    open("conversation", id);
  }
  return (
    <Card>
      {lookup ? (
        <>
          <Field title={t("search")} value={search} onChangeText={setSearch} editable={!busy} />
          <Feedback error={error} denied={denied} loading={Boolean(query && !value)} />
          <Empty rows={value?.items} />
          <Row>
            {value?.items.map((person) => (
              <Button
                key={person.id}
                title={person.userName}
                onPress={() => add(person.id)}
                disabled={busy || !guid.test(person.id) || ids?.includes(person.id.toLowerCase())}
              />
            ))}
          </Row>
        </>
      ) : null}
      <Field
        title={t("people")}
        value={participants}
        onChangeText={setParticipants}
        autoCorrect={false}
        multiline
        editable={!busy}
      />
      <Button title={t("newChat")} primary disabled={!ids || busy} onPress={() => run(begin)} />
      <Feedback loading={busy} />
      <Status text={message} />
    </Card>
  );
}

export function Chats() {
  const { can, t } = useUI();
  const [page, setPage] = useState(1);
  const { value, error, denied } = useData<Channel[]>("/chat/channels?pageSize=20&page=" + page);
  return (
    <>
      <Connection />
      {can("Chat.Channels.Create") ? <StartConversation /> : null}
      <Feedback error={error} denied={denied} loading={!value} />
      <Empty rows={value} />
      {value?.map((item) => (
        <Card key={item.id}>
          <Heading item={item} />
          <Button
            title={t("link")}
            disabled={!guid.test(item.id)}
            onPress={() => open("conversation", item.id)}
          />
        </Card>
      ))}
      <Pager page={page} set={setPage} more={value?.length === 20} />
    </>
  );
}

function MessageList({ rows }: { rows: Message[] }) {
  return (
    <>
      <Empty rows={rows} />
      {uniqueChronological(rows).map((message) => (
        <Card key={message.id}>
          <Txt variant="label">{message.authorUserId}</Txt>
          <Timestamp raw={message.createdAtUtc} />
          {message.body ? <Txt>{message.body}</Txt> : null}
          {message.attachments.map((file) =>
            file.fileAssetId && guid.test(file.fileAssetId) ? (
              <OpenFile key={file.id} id={file.fileAssetId} name={file.originalFileName} />
            ) : (
              <Txt key={file.id} muted>
                {file.originalFileName}
              </Txt>
            ),
          )}
        </Card>
      ))}
    </>
  );
}

function Composer({ id, enabled }: { id: string; enabled: boolean }) {
  const { t, can, reload } = useUI();
  const { busy, run, message, setMessage } = useAction();
  const [body, compose] = useState("");
  const [file, attach] = useState<Attachment>();
  const write = useWrites();
  const uploads = can("Files.Upload");
  const valid = Boolean(body.trim() || (uploads && file));

  async function send() {
    if (!enabled || !valid) return;
    await write<void>("POST", "/chat/channels/" + id + "/messages", {
      body: body.trim(),
      attachments: uploads && file ? [file] : [],
    });
    compose("");
    attach(undefined);
    setMessage(t("saved"));
    reload();
  }

  return (
    <Card>
      <Field title={t("message")} multiline value={body} onChangeText={compose} editable={!busy} />
      {uploads && file ? (
        <Row>
          <Txt>{file.fileName}</Txt>
          <Button title={t("close")} disabled={busy} onPress={() => attach(undefined)} />
        </Row>
      ) : null}
      {uploads && !busy ? (
        <Picker
          owner="ChatChannel"
          id={id}
          done={async (asset) => {
            const scope = api.signal;
            const url = await inlineAddress(asset.id);
            if (scope.aborted) return;
            attach({
              fileAssetId: asset.id,
              fileName: asset.originalFileName,
              contentType: asset.contentType,
              sizeBytes: asset.sizeBytes,
              url,
            });
          }}
        />
      ) : null}
      <Button
        title={t("send")}
        primary
        disabled={!valid || busy || !enabled}
        onPress={() => run(send)}
      />
      <Feedback loading={busy} />
      <Status text={message} />
    </Card>
  );
}

export function Conversation({ id }: { id: string }) {
  const { can, join } = useUI();
  const path = "/chat/channels/" + id;
  const channel = useData<Channel>(path);
  const list = useData<Message[]>(path + "/messages?pageSize=50");
  useFocusEffect(
    useCallback(() => {
      join(id);
      return () => join(null);
    }, [id, join]),
  );

  return (
    <>
      <Connection />
      <Feedback
        error={channel.error || list.error}
        denied={channel.denied || list.denied}
        loading={!channel.value || !list.value}
      />
      {channel.value ? (
        <Card>
          <Heading item={channel.value} />
        </Card>
      ) : null}
      {channel.value && list.value ? <MessageList rows={list.value} /> : null}
      {can("Chat.Messages.Send") && !channel.error ? (
        <Composer id={id} enabled={Boolean(channel.value)} />
      ) : null}
    </>
  );
}
