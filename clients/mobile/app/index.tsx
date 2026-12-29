import { router } from "expo-router";
import React, { useState } from "react";
import { Languages } from "../src/features/account";
import { Inbox } from "../src/features/inbox";
import { requirements, Status } from "../src/features/shared";
import { api, configured } from "../src/native";
import { ApiError } from "../src/session";
import {
  Button,
  Card,
  Feedback,
  Field,
  Page,
  Row,
  Txt,
  useAction,
  useData,
  useUI,
} from "../src/ui";

function Login() {
  const { t, failure, startup } = useUI();
  const [tenant, organization] = useState("");
  const [email, address] = useState("");
  const [password, secret] = useState("");
  const [challenge, requireCode] = useState(false);
  const [code, setCode] = useState("");
  const { run, busy, message, setMessage } = useAction();
  const valid = Boolean(
    configured && tenant.trim() && email.trim() && password && (!challenge || code.trim()),
  );

  async function submit() {
    if (!valid) return;
    try {
      await api.login(tenant, email, password, challenge ? code.trim() : undefined);
    } catch (error) {
      if (!(error instanceof ApiError)) throw error;
      if (["Identity.TwoFactorRequired", "Identity.TwoFactorInvalid"].includes(error.code)) {
        requireCode(true);
        setCode("");
        setMessage(t(error.code === "Identity.TwoFactorInvalid" ? "invalid" : "code"));
      } else if (error.status === 401) {
        setMessage(t("invalid"));
      } else if (error.status === 403) {
        setMessage(t("denied"));
      } else {
        setMessage(t("error"));
      }
    }
  }

  function resetChallenge() {
    requireCode(false);
    setCode("");
    setMessage("");
  }

  return (
    <Page title={t("signIn")}>
      {!configured ? <Status text={t("setup")} /> : null}
      {failure ? (
        <Card>
          <Status text={t(failure)} />
          {failure === "restoreFailed" ? (
            <Button title={t("retryRestore")} disabled={busy} onPress={() => run(startup)} />
          ) : null}
        </Card>
      ) : null}
      <Card>
        <Field
          title={t("tenant")}
          value={tenant}
          autoCorrect={false}
          editable={!busy}
          onChangeText={(value) => {
            resetChallenge();
            organization(value);
          }}
        />
        <Field
          title={t("email")}
          value={email}
          keyboardType="email-address"
          autoComplete="email"
          autoCorrect={false}
          editable={!busy}
          onChangeText={(value) => {
            resetChallenge();
            address(value);
          }}
        />
        <Field
          title={t("password")}
          value={password}
          secureTextEntry
          autoComplete="current-password"
          editable={!busy}
          onChangeText={(value) => {
            resetChallenge();
            secret(value);
          }}
        />
        {challenge ? (
          <Field
            title={t("code")}
            value={code}
            onChangeText={setCode}
            keyboardType="number-pad"
            autoComplete="one-time-code"
            maxLength={8}
            editable={!busy}
          />
        ) : null}
        <Status text={message} />
        <Feedback loading={busy} />
        <Button title={t("signIn")} primary disabled={busy || !valid} onPress={() => run(submit)} />
      </Card>
      <Languages />
    </Page>
  );
}

function Workspace() {
  const { t, lang, can } = useUI();
  const tickets = can("Tickets.View");
  const inbox = can("Notifications.Inbox.View");
  const totals = useData<{ totalCount: number }>(tickets ? "/tickets?pageNumber=1&pageSize=1" : "");
  const unread = useData<number>(inbox ? "/notifications/unread-count" : "");
  return (
    <>
      {tickets || inbox ? (
        <Card>
          <Row>
            {tickets ? (
              <Txt>
                {t("tickets")} · {totals.value?.totalCount?.toLocaleString(lang)}
              </Txt>
            ) : null}
            {inbox ? (
              <Txt>
                {t("unread")} · {unread.value?.toLocaleString(lang)}
              </Txt>
            ) : null}
          </Row>
          <Feedback
            error={totals.error || unread.error}
            denied={totals.denied || unread.denied}
            loading={(tickets && !totals.value) || (inbox && unread.value === undefined)}
          />
        </Card>
      ) : null}
      <Row>
        {(["tickets", "inbox", "files", "chat", "account"] as const).map((name) =>
          name === "account" || can(requirements[name]) ? (
            <Button
              key={name}
              title={t(name)}
              icon={name}
              expand
              onPress={() => router.push({ pathname: "/section/[name]", params: { name } })}
            />
          ) : null,
        )}
      </Row>
      {inbox ? (
        <>
          <Txt variant="heading">{t("latest")}</Txt>
          <Inbox compact />
        </>
      ) : null}
    </>
  );
}

function Home() {
  const { t, profile, permissionsLoaded } = useUI();
  return (
    <Page title={t("home")}>
      <Txt variant="heading">{[t("welcome"), profile.firstName].filter(Boolean).join(" ")}</Txt>
      <Row>
        <Txt muted>{t("workspace")}</Txt>
        <Txt>{api.tenant}</Txt>
      </Row>
      {permissionsLoaded ? <Workspace /> : <Feedback loading />}
    </Page>
  );
}

export default function Index() {
  const { t, ready, active, epoch } = useUI();
  if (!ready)
    return (
      <Page title={t("welcome")}>
        <Feedback loading />
      </Page>
    );
  return active ? <Home key={epoch} /> : <Login key={epoch} />;
}
