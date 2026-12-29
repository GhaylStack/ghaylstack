import { Image } from "expo-image";
import * as Sharing from "expo-sharing";
import { useState } from "react";
import { api, type Asset, preview, upload } from "../native";
import { Button, Card, Feedback, Row, Txt, useAction, useData, useUI } from "../ui";
import { Empty, guid, Pager, Status } from "./shared";

export function Picker({
  owner,
  id,
  done,
}: {
  owner: string;
  id: string | null;
  done: (asset: Asset) => Promise<void>;
}) {
  const { t } = useUI();
  const { run, busy, message, setMessage } = useAction();
  const [pending, setPending] = useState<Asset>();

  async function finish(asset: Asset) {
    setPending(asset);
    await done(asset);
    setPending(undefined);
    setMessage(t("saved"));
  }

  async function choose(photo: boolean) {
    const scope = api.signal;
    const asset = await upload(owner, id, photo);
    if (asset && !scope.aborted) await finish(asset);
  }

  return (
    <>
      <Row>
        <Button title={t("upload")} disabled={busy} onPress={() => run(() => choose(false))} />
        <Button title={t("photo")} disabled={busy} onPress={() => run(() => choose(true))} />
      </Row>
      <Feedback loading={busy} />
      <Status text={message} />
      {pending && !busy ? (
        <Row>
          <Txt>{pending.originalFileName}</Txt>
          <Button title={t("retry")} onPress={() => run(() => finish(pending))} />
        </Row>
      ) : null}
    </>
  );
}

type Preview = Awaited<ReturnType<typeof preview>>;

export function OpenFile({ id, name }: { id: string; name?: string }) {
  const { t } = useUI();
  const { busy, message, run, setMessage } = useAction();
  const [inline, setInline] = useState<Preview>();
  async function show() {
    const scope = api.signal;
    const item = await preview(id);
    if (scope.aborted) return;
    if (/^image\/(png|jpeg|webp|gif)$/i.test(item.type)) {
      setInline(item);
    } else {
      if (!(await Sharing.isAvailableAsync())) throw new Error("Sharing unavailable");
      if (!scope.aborted) {
        await Sharing.shareAsync(item.uri, { mimeType: item.type, dialogTitle: item.name });
      }
    }
  }
  return (
    <>
      <Button
        title={name || t("preview")}
        onPress={() => run(show)}
        disabled={busy || !guid.test(id)}
      />
      <Feedback loading={busy} />
      <Status text={message} />
      {inline ? (
        <Image
          accessible
          accessibilityLabel={inline.name || t("attachment")}
          source={{ uri: inline.uri }}
          cachePolicy="none"
          recyclingKey={inline.uri}
          contentFit="contain"
          style={{ width: "100%", height: 260 }}
          onError={() => {
            setInline(undefined);
            setMessage(t("error"));
          }}
        />
      ) : null}
    </>
  );
}

export function Files() {
  const [page, setPage] = useState(1);
  const { lang, reload } = useUI();
  const { value, error, denied } = useData<Asset[]>("/files/mine?pageSize=20&page=" + page);
  return (
    <>
      <Card>
        <Picker
          owner="MyFiles"
          id={null}
          done={async () => {
            setPage(1);
            reload();
          }}
        />
      </Card>
      <Feedback error={error} denied={denied} loading={!value} />
      <Empty rows={value} />
      {value?.map((asset) => (
        <Card key={asset.id}>
          <Txt variant="heading">{asset.originalFileName}</Txt>
          <Txt muted>
            {asset.contentType} · {Math.ceil(asset.sizeBytes / 1024).toLocaleString(lang)} KiB
          </Txt>
          <OpenFile id={asset.id} />
        </Card>
      ))}
      <Pager page={page} set={setPage} more={value?.length === 20} />
    </>
  );
}
