import { router } from "expo-router";
import { useState } from "react";
import { api, call } from "../native";
import { enroll, pushEnabled } from "../push-navigation";
import {
  Button,
  Card,
  Feedback,
  Field,
  Row,
  Txt,
  supportedLanguages,
  useAction,
  useUI,
} from "../ui";
import { Status } from "./shared";

const languageOptions = supportedLanguages([
  ["ar", "العربية"],
  ["en", "English"],
]);

export function Languages() {
  const { prefs, lang, mode, t, preferenceError } = useUI();
  return (
    <>
      <Txt variant="label">{t("language")}</Txt>
      <Row>
        {languageOptions.map(([code, title]) => (
          <Button
            key={code}
            title={title}
            primary={lang === code}
            onPress={() => prefs(code, mode)}
          />
        ))}
      </Row>
      <Status text={preferenceError ? t("error") : ""} />
    </>
  );
}

export function Account() {
  const { profile, lang, mode, prefs, signOut, t } = useUI();
  const [password, current] = useState("");
  const [newPassword, change] = useState("");
  const [confirmNewPassword, confirm] = useState("");
  const { run, busy, message, setMessage } = useAction();
  const name = [profile.firstName, profile.lastName].filter(Boolean).join(" ") || profile.userName;
  const valid = Boolean(password && newPassword && newPassword === confirmNewPassword);

  async function exit() {
    const operation = signOut();
    router.replace("/");
    await operation;
  }

  async function update() {
    const session = api.signal;
    await call("/identity/change-password", "POST", { password, newPassword, confirmNewPassword });
    if (!session.aborted) await exit();
  }

  return (
    <>
      <Card>
        <Txt variant="heading">{name}</Txt>
        <Txt>{profile.email}</Txt>
        <Txt muted>
          {t("workspace")} · {api.tenant}
        </Txt>
      </Card>
      <Card>
        <Languages />
        <Txt variant="label">{t("theme")}</Txt>
        <Row>
          {(["system", "light", "dark"] as const).map((option) => (
            <Button
              key={option}
              title={t(option)}
              primary={option === mode}
              onPress={() => prefs(lang, option)}
            />
          ))}
        </Row>
        {pushEnabled ? (
          <Button
            title={t("push")}
            disabled={busy}
            onPress={() =>
              run(async () => {
                await enroll(t("inbox"));
                setMessage(t("saved"));
              })
            }
          />
        ) : null}
      </Card>
      <Card>
        <Txt variant="heading">{t("change")}</Txt>
        <Field
          title={t("password")}
          value={password}
          onChangeText={current}
          secureTextEntry
          autoComplete="current-password"
          editable={!busy}
        />
        <Field
          title={t("newPassword")}
          value={newPassword}
          onChangeText={change}
          secureTextEntry
          autoComplete="new-password"
          editable={!busy}
        />
        <Field
          title={t("confirm")}
          value={confirmNewPassword}
          onChangeText={confirm}
          secureTextEntry
          autoComplete="new-password"
          editable={!busy}
        />
        <Button title={t("change")} primary disabled={!valid || busy} onPress={() => run(update)} />
      </Card>
      <Feedback loading={busy} />
      <Status text={message} />
      <Button title={t("switchTenant")} disabled={busy} onPress={() => run(exit)} />
      <Button title={t("logout")} disabled={busy} onPress={() => run(exit)} />
    </>
  );
}
