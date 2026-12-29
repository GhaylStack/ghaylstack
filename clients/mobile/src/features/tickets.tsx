import { useState } from "react";
import { display } from "../labels";
import { api } from "../native";
import { attachmentId } from "../resources";
import { Button, Card, Feedback, Field, Row, Txt, useAction, useData, useUI } from "../ui";
import { OpenFile, Picker } from "./files";
import { Empty, guid, open, Pager, Status, Timestamp, useWrites } from "./shared";

const priorities = ["Low", "Medium", "High", "Critical"] as const;
const filters = ["All", "Open", "InProgress", "Resolved", "Closed"] as const;
type Target = { kind: string; status: string; dueAtUtc: string };
type Item = {
  id: string;
  number: string;
  title: string;
  description?: string;
  priority: string;
  status: string;
  sla?: { targets: Target[] };
};
type Comment = { id: string; body: string; createdAtUtc: string };

function Summary({ ticket }: { ticket: Item }) {
  const { lang } = useUI();
  return (
    <>
      <Txt muted variant="label">
        {ticket.number}
      </Txt>
      <Txt variant="heading">{ticket.title}</Txt>
      <Txt>
        {display(lang, ticket.priority)} · {display(lang, ticket.status)}
      </Txt>
    </>
  );
}

function Editor({ item, close }: { item?: Item; close: () => void }) {
  const { t, lang, reload } = useUI();
  const [title, setTitle] = useState(item?.title ?? "");
  const [description, describe] = useState(item?.description ?? "");
  const [priority, select] = useState(item?.priority ?? "Medium");
  const { run, busy, message } = useAction();
  const write = useWrites();

  async function submit() {
    const session = api.signal;
    const fields = { title: title.trim(), description, priority };
    const id = item
      ? await write<void>("PUT", "/tickets/" + item.id, fields)
      : await write<string>("POST", "/tickets", fields);
    if (session.aborted) return;
    if (!item && (!id || !guid.test(id))) throw new Error("Missing ticket");
    close();
    reload();
    if (id) open("ticket", id);
  }
  return (
    <Card>
      <Field title={t("title")} value={title} onChangeText={setTitle} editable={!busy} />
      <Field
        title={t("description")}
        multiline
        value={description}
        onChangeText={describe}
        editable={!busy}
      />
      <Txt variant="label">{t("priority")}</Txt>
      <Row>
        {priorities.map((option) => (
          <Button
            key={option}
            title={display(lang, option)}
            primary={priority === option}
            disabled={busy}
            onPress={() => select(option)}
          />
        ))}
      </Row>
      <Row>
        <Button
          title={t(item ? "update" : "add")}
          primary
          disabled={!title.trim() || busy}
          onPress={() => run(submit)}
        />
        <Button title={t("back")} disabled={busy} onPress={close} />
      </Row>
      <Feedback loading={busy} />
      <Status text={message} />
    </Card>
  );
}

export function Tickets() {
  const { lang, can, t } = useUI();
  const [page, setPage] = useState(1);
  const [search, setSearch] = useState("");
  const [status, setStatus] = useState<(typeof filters)[number]>("All");
  const [creating, create] = useState(false);
  const query =
    "?pageNumber=" +
    page +
    "&pageSize=20&search=" +
    encodeURIComponent(search.trim()) +
    (status === "All" ? "" : "&status=" + status);
  const { value, error, denied } = useData<{ items: Item[]; hasNext: boolean }>("/tickets" + query);
  return (
    <>
      {can("Tickets.Create") ? (
        creating ? (
          <Editor close={() => create(false)} />
        ) : (
          <Button title={t("add")} primary onPress={() => create(true)} />
        )
      ) : null}
      <Field
        title={t("search")}
        value={search}
        onChangeText={(text) => {
          setSearch(text);
          setPage(1);
        }}
      />
      <Row>
        {filters.map((option) => (
          <Button
            key={option}
            title={option === "All" ? t("all") : display(lang, option)}
            primary={status === option}
            onPress={() => {
              setStatus(option);
              setPage(1);
            }}
          />
        ))}
      </Row>
      <Feedback error={error} denied={denied} loading={!value} />
      <Empty rows={value?.items} />
      {value?.items.map((ticket) => (
        <Card key={ticket.id}>
          <Summary ticket={ticket} />
          <Button
            title={t("link")}
            disabled={!guid.test(ticket.id)}
            onPress={() => open("ticket", ticket.id)}
          />
        </Card>
      ))}
      <Pager page={page} set={setPage} more={Boolean(value?.hasNext)} />
    </>
  );
}

function Discussion({ path }: { path: string }) {
  const { t } = useUI();
  const { value, error, denied } = useData<Comment[]>(path);
  return (
    <>
      <Txt variant="heading">{t("comments")}</Txt>
      <Feedback error={error} denied={denied} loading={!value} />
      <Empty rows={value} />
      {value?.map((comment) => {
        const id = attachmentId(comment.body);
        return (
          <Card key={comment.id}>
            <Timestamp raw={comment.createdAtUtc} />
            {id ? <OpenFile id={id} name={t("attachment")} /> : <Txt>{comment.body}</Txt>}
          </Card>
        );
      })}
    </>
  );
}

export function Ticket({ id }: { id: string }) {
  const { can, lang, reload, t } = useUI();
  const [editing, edit] = useState<Item>();
  const [assignee, assign] = useState("");
  const [comment, compose] = useState("");
  const { run, busy, message, setMessage } = useAction();
  const write = useWrites();
  const root = "/tickets/" + id;
  const { value, error, denied } = useData<Item>(root);

  async function apply(action: string, payload?: unknown) {
    await write<void>("POST", root + "/" + action, payload);
    setMessage(t("saved"));
    reload();
  }

  const canResolve =
    can("Tickets.Resolve") && (value?.status === "Open" || value?.status === "InProgress");
  const canClose = can("Tickets.Close") && value?.status === "Resolved";
  const canReopen =
    can("Tickets.Reopen") && (value?.status === "Resolved" || value?.status === "Closed");
  const owner = assignee.trim();
  return (
    <>
      <Feedback error={error} denied={denied} loading={!value || busy} />
      <Status text={message} />
      {value ? (
        <Card>
          <Summary ticket={value} />
          {value.description ? <Txt>{value.description}</Txt> : null}
          {value.sla?.targets.map((target) => (
            <Row key={target.kind}>
              <Txt>
                {display(lang, target.kind)} · {display(lang, target.status)}
              </Txt>
              <Timestamp raw={target.dueAtUtc} />
            </Row>
          ))}
          <Row>
            {can("Tickets.Update") && !editing ? (
              <Button title={t("update")} disabled={busy} onPress={() => edit(value)} />
            ) : null}
            {canResolve ? (
              <Button
                title={t("resolve")}
                disabled={busy}
                onPress={() => run(() => apply("resolve", { resolutionNote: null }))}
              />
            ) : null}
            {canClose ? (
              <Button
                title={t("close")}
                disabled={busy}
                onPress={() => run(() => apply("close"))}
              />
            ) : null}
            {canReopen ? (
              <Button
                title={t("reopen")}
                disabled={busy}
                onPress={() => run(() => apply("reopen"))}
              />
            ) : null}
          </Row>
        </Card>
      ) : null}
      {editing && !error && can("Tickets.Update") ? (
        <Editor item={editing} close={() => edit(undefined)} />
      ) : null}
      {value && can("Tickets.Assign") ? (
        <Card>
          <Field
            title={t("assignee")}
            value={assignee}
            onChangeText={assign}
            autoCorrect={false}
            editable={!busy}
          />
          <Button
            title={t("assign")}
            disabled={busy || !guid.test(owner)}
            onPress={() =>
              run(async () => {
                await apply("assign", { assigneeUserId: owner });
                assign("");
              })
            }
          />
        </Card>
      ) : null}
      {value ? <Discussion path={root + "/comments"} /> : null}
      {value && can("Tickets.Comment") ? (
        <Card>
          <Field
            title={t("message")}
            value={comment}
            onChangeText={compose}
            multiline
            editable={!busy}
          />
          <Button
            title={t("send")}
            disabled={busy || !comment.trim()}
            primary
            onPress={() =>
              run(async () => {
                await apply("comments", { body: comment.trim() });
                compose("");
              })
            }
          />
          {can("Files.Upload") ? (
            <Picker
              owner="Ticket"
              id={id}
              done={async (asset) => {
                if (!guid.test(asset.id)) throw new Error("Invalid attachment");
                await apply("comments", { body: "file-asset:" + asset.id });
              }}
            />
          ) : null}
        </Card>
      ) : null}
    </>
  );
}
