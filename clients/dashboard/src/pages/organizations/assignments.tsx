import { useEffect, useRef, useState, type FormEvent } from "react";
import { UserPicker } from "@/components/identity/user-picker";
import { useTranslation } from "react-i18next";
import type { Assignment } from "@/api/organizations";
import { useAuth } from "@/auth/use-auth";
import { Combobox, EntityListCard, ErrorBand, Field } from "@/components/list";
import { Button } from "@/components/ui/button";
import { Input } from "@/components/ui/input";
import { Dialog, DialogContent, DialogHeader, DialogTitle, DialogDescription, DialogBody, DialogFooter, DialogClose } from "@/components/ui/dialog";
import { describe } from "@/lib/list-helpers";
import { regionalDateFormatter } from "@/lib/regional";
import { useOrganizationWrite, useOrganizations } from "./hooks";

const scopeChoices = [
  ["Permissions.Organizations.View", "view"],
  ["Permissions.Organizations.ManageHierarchy", "hierarchy"],
  ["Permissions.Organizations.ManageMembers", "members"],
  ["Permissions.Workflows.ManageDefinitions", "scopeManageDefinitions"],
  ["Permissions.Workflows.Request", "scopeRequest"],
  ["Permissions.Workflows.Approve", "scopeApprove"],
  ["Permissions.Tickets.View", "scopeTicketView"],
  ["Permissions.Tickets.Respond", "scopeTicketRespond"],
  ["Permissions.Workflows.Delegate", "scopeDelegate"],
] as const;

function AssignmentForm({ id, grants, close }: { id: string; grants: boolean; close: () => void }) {
  const { t } = useTranslation("organizations");
  const { user } = useAuth();
  const [activeSelection, setActiveSelection] = useState(false);
  const [selected, setSelected] = useState<string | null>(null);
  const choices = scopeChoices.filter(([value]) => user?.permissions.includes(value));
  const [permission, setPermission] = useState<string | null>(choices[0]?.[0] ?? null);
  const eligible = !!selected && activeSelection &&
    (!grants || (selected !== user?.id && choices.some(([value]) => value === permission)));
  const write = useOrganizationWrite();
  function save(event: FormEvent<HTMLFormElement>) {
    event.preventDefault();
    if (!eligible) return;
    const values = new FormData(event.currentTarget);
    const from = String(values.get("from") || "");
    const until = String(values.get("until") || "");
    write.mutate({ path: `units/${id}/${grants ? "grants" : "memberships"}`,
      body: { id, userId: selected, validFromUtc: new Date(from).toISOString(),
        validUntilUtc: until ? new Date(until).toISOString() : null,
        ...(grants ? { permission, includeDescendants: values.has("include") } : { isPrimary: values.has("include") }) } },
      { onSuccess: close });
  }
  return <EntityListCard className="p-4"><form className="grid gap-4" onSubmit={save}>
    <UserPicker value={selected} placeholder={t("findUser")} onChange={(next, profile) => {
      setSelected(next);
      setActiveSelection(profile?.isActive ?? false);
    }} />
    {selected && !eligible && <ErrorBand message={t("ineligible")} />}
    {grants && <Combobox label={t("permission")} value={permission} onChange={setPermission}
      options={choices.map(([value, key]) => ({ value, label: t(key) }))} />}
    <div className="grid gap-3 sm:grid-cols-2">
      <Field id="org-from" label={t("start")} required><Input id="org-from" name="from" type="datetime-local" required /></Field>
      <Field id="org-until" label={t("until")}><Input id="org-until" name="until" type="datetime-local" /></Field>
    </div>
    <label className="flex items-center gap-2"><input name="include" type="checkbox" />{t(grants ? "descendants" : "primary")}</label>
    <div className="flex gap-2"><Button disabled={write.isPending || !eligible} type="submit">{t("save")}</Button>
      <Button variant="outline" type="button" onClick={close}>{t("cancel")}</Button></div>
  </form></EntityListCard>;
}

const week = 7 * 24 * 60 * 60 * 1000;
function period(row: Assignment, now: number) {
  if (row.revokedOnUtc || row.endedOnUtc) return "closed";
  if (Date.parse(row.validFromUtc) > now) return "scheduled";
  if (!row.validUntilUtc) return "current";
  const remaining = Date.parse(row.validUntilUtc) - now;
  return remaining <= 0 ? "expired" : remaining <= week ? "expiring" : "current";
}

export function Assignments({ id, unitName, grants, active }: {
  id: string; unitName: string; grants: boolean; active: boolean;
}) {
  const { t, i18n } = useTranslation("organizations");
  const [adding, setAdding] = useState(false);
  const [search, setSearch] = useState("");
  const [filter, setFilter] = useState("all");
  const [review, setReview] = useState<string | null>(null);
  const searchInput = useRef<HTMLInputElement>(null);
  const trigger = useRef<HTMLButtonElement>(null);
  const [now, setNow] = useState(Date.now);
  useEffect(() => {
    const update = () => setNow(Date.now());
    const timer = window.setInterval(update, 30_000);
    window.addEventListener("focus", update);
    return () => { clearInterval(timer); window.removeEventListener("focus", update); };
  }, []);
  const path = `units/${id}/${grants ? "grants" : "memberships"}`;
  const rows = useOrganizations<Assignment[]>(path);
  const write = useOrganizationWrite();
  if (rows.error) return <ErrorBand message={describe(rows.error)} />;
  if (!rows.data) return <p role="status">{t("loading")}</p>;

  const date = regionalDateFormatter(i18n.language, { dateStyle: "medium", timeStyle: "short" });
  const stamp = (iso: string) => <time dateTime={iso}><bdi>{date.format(new Date(iso))}</bdi></time>;
  const status = (key: ReturnType<typeof period>) => key === "closed" ? t(grants ? "revoked" : "ended") : t(key);
  const term = search.trim().toLowerCase();
  const entries = rows.data.map(row => {
    const key = scopeChoices.find(([value]) => value === row.permission)?.[1];
    const title = grants ? key ? t(key) : row.permission || t("permission") : t(row.isPrimary ? "primary" : "additional");
    return { row, title, state: period(row, now) } as const;
  });
  function details({ row, state, title }: typeof entries[number]) {
    const ended = row.endedOnUtc || row.revokedOnUtc;
    return <div className="min-w-0 space-y-1 text-sm [overflow-wrap:anywhere]">
      <p className="font-semibold"><bdi>{title}</bdi> · {status(state)}</p>
      <p className="text-muted-foreground"><bdi dir="ltr">{row.userId}</bdi></p>
      <p>{stamp(row.validFromUtc)} – {row.validUntilUtc ? stamp(row.validUntilUtc) : t("noEnd")}</p>
      {ended && <p>{status("closed")} · {stamp(ended)}</p>}
      {grants && <p>{t(row.includeDescendants ? "descendants" : "direct")}</p>}
    </div>;
  }
  const selected = entries.find(({ row, state }) => row.id === review && state !== "closed");
  const matches = entries.filter(({ row, title }) => [row.userId, row.permission, title].some(text => text?.toLowerCase().includes(term)));
  const inPeriod = (key: string, state: string) => key === "all" || key === state || (key === "current" && state === "expiring");
  const visible = matches.filter(({ state }) => inPeriod(filter, state));
  if (filter === "expiring") visible.sort((a, b) => Date.parse(a.row.validUntilUtc!) - Date.parse(b.row.validUntilUtc!));
  const action = t(grants ? "revoke" : "end");
  return <section className="min-w-0 space-y-3 [overflow-wrap:anywhere]">
    {active && !adding && <Button onClick={() => setAdding(true)}>{t(grants ? "grant" : "assign")}</Button>}
    {adding && <AssignmentForm id={id} grants={grants} close={() => setAdding(false)} />}
    <EntityListCard className="space-y-3 p-4">
      <div className="grid gap-3 sm:grid-cols-2">
        <label className="min-w-0">{t(grants ? "findGrant" : "findMember")}
          <Input ref={searchInput} type="search" autoComplete="off" dir="auto" value={search} onChange={e => setSearch(e.target.value)} />
        </label>
        <label className="min-w-0">{t("period")}
          <select className="block h-9 w-full rounded-md border bg-[var(--color-card)] px-2"
            value={filter} onChange={e => setFilter(e.target.value)}>
            <option value="all">{t("all")} ({matches.length})</option>
            {(["current", "expiring", "scheduled", "expired", "closed"] as const).map(key =>
              <option key={key} value={key}>{status(key)} ({matches.filter(m => inPeriod(key, m.state)).length})</option>)}
          </select>
        </label>
      </div>
      <p className="text-sm text-muted-foreground">{t("periodHelp")} <bdi>{date.resolvedOptions().timeZone}</bdi></p>
      <p role="status">{visible.length ? t("showing", { number: visible.length, total: rows.data.length }) : t("empty")}</p>
      {visible.map(entry =>
        <article key={entry.row.id} className="flex flex-wrap items-center justify-between gap-3 border-t pt-3">
          {details(entry)}
          {entry.state !== "closed" && <Button variant="outline" disabled={write.isPending} onClick={event => {
            trigger.current = event.currentTarget;
            setReview(entry.row.id);
          }}>{action}</Button>}
        </article>)}
    </EntityListCard>
    {selected && <Dialog open onOpenChange={open => { if (!open && !write.isPending) setReview(null); }}>
      <DialogContent className="max-h-[90dvh] overflow-auto" onCloseAutoFocus={event => {
        event.preventDefault();
        (trigger.current?.isConnected && !trigger.current.disabled ? trigger.current : searchInput.current)?.focus();
      }}>
        <DialogHeader>
          <DialogTitle className="pe-8">{action}</DialogTitle>
          <DialogDescription>{t(grants ? "revokeHelp" : "endHelp")}</DialogDescription>
        </DialogHeader>
        <DialogBody className="min-w-0 space-y-2 [overflow-wrap:anywhere]">
          <bdi>{unitName}</bdi>{details(selected)}
        </DialogBody>
        <DialogFooter>
          <DialogClose asChild><Button variant="outline" disabled={write.isPending}>{t("cancel")}</Button></DialogClose>
          <Button variant="destructive" disabled={write.isPending} onClick={() => write.mutate({
            path: `${path}/${selected.row.id}/${grants ? "revoke" : "end"}`
          }, { onSuccess: () => setReview(null) })}>{action}</Button>
        </DialogFooter>
      </DialogContent>
    </Dialog>}
  </section>;
}
