import { useState } from "react"
import { Plus, X } from "lucide-react"
import { toast } from "sonner"
import { createWebhookSubscription, SUGGESTED_EVENT_TYPES } from "@/api/webhooks"
import { useGrants } from "@/auth/use-auth"
import { Editor, Entry, type DialogState } from "@/components/controls"
import { Button } from "@/components/ui/button"
import { useCommand } from "@/hooks/operations"
import { useOperatorTerms } from "@/lib/operator-terms"
import { WebhooksPermissions } from "@/lib/permissions"
import { useLabels } from "@/lib/text"

type Props = DialogState & { onCreated?: (id: string) => void }
function valid(value: string) {
  try {
    const target = new URL(value)
    return /^https?:\/\//i.test(value) && !target.username && !target.password && !/[\\\s]/u.test(value)
  } catch {
    return false
  }
}

export function CreateWebhookDialog(props: Props) {
  const can = useGrants()
  return <>{props.open && can(WebhooksPermissions.Subscriptions.Create) && <Registration {...props} />}</>
}

function Registration({ onCreated, ...props }: Props) {
  const text = useLabels("webhooks")
  const term = useOperatorTerms()
  const [url, setUrl] = useState("")
  const [entry, setEntry] = useState("")
  const [secret, setSecret] = useState("")
  const [tags, setTags] = useState<string[]>([])
  const [missing, showMissing] = useState(false)
  const send = useCommand(() => createWebhookSubscription({ url, events: tags, secret }), ["webhooks"], result => {
    toast.success(text("create.toast.created"), { description: text("create.toast.createdDesc") })
    props.onOpenChange(false)
    if (result) onCreated?.(result)
  })
  function add(value: string) {
    const events = value.trim().toLowerCase().split(/[,،\s]+/).filter(Boolean)
    if (!events.length) return
    setTags([...new Set([...tags, ...events])])
    setEntry("")
    showMissing(false)
  }
  return <Editor {...props} title={text("create.title")} description={text("create.description", { header: "X-GhaylStack-Signature" })}
    action={text("create.submit")} error={send.error} pending={send.isPending} disabled={!valid(url.trim()) || secret.length > 256}
    onSubmit={() => {
      if (entry.trim()) add(entry)
      else if (!tags.length) showMissing(true)
      else send.mutate()
    }}>
    <Entry label={text("create.url")} type="url" dir="ltr" required value={url} onChange={e => setUrl(e.target.value)}
      error={url && !valid(url.trim()) ? text("create.validation.url") : undefined} />
    <fieldset className="stack">
      <legend>{text("create.events", { count: tags.length })}</legend>
      {!!tags.length && <div className="inline">{tags.map(tag => <Button size="sm" variant="soft" key={tag}
        aria-label={text("create.removeEvent", { event: tag })} onClick={() => setTags(tags.filter(value => value !== tag))}>
        <bdi>{tag}</bdi><X size={13} />
      </Button>)}</div>}
      <div className="inline">
        <input className="grow" aria-label={text("create.events", { count: tags.length })} value={entry} dir="ltr"
          onChange={e => setEntry(e.target.value)} placeholder={text(tags.length ? "create.eventPlaceholderMore" : "create.eventPlaceholderEmpty")}
          onKeyDown={e => {
            if (!e.nativeEvent.isComposing && ["Enter", ",", "،"].includes(e.key)) {
              e.preventDefault()
              add(entry)
            }
          }} />
        <Button variant="outline" size="icon" aria-label={term("addEvent")} onClick={() => add(entry)}><Plus size={16} /></Button>
      </div>
      {missing && <small role="alert">{text("create.toast.pickEvent")}</small>}
      <small>{text("create.suggested")}</small>
      <div className="inline">{SUGGESTED_EVENT_TYPES.filter(tag => !tags.includes(tag)).map(tag =>
        <Button key={tag} size="xs" variant="outline" onClick={() => add(tag)}><bdi>{tag}</bdi></Button>)}</div>
    </fieldset>
    <Entry type="password" autoComplete="new-password" label={text("create.secret")} value={secret}
      hint={text("create.secretHint")} placeholder={text("create.secretPlaceholder")} maxLength={256}
      onChange={e => setSecret(e.target.value)} />
  </Editor>
}
