import { Field } from "./field"

export function SettingsField({ id, label, children }: { id: string, label: string, children: React.ReactNode }) {
  return <Field id={id} label={label} className="settings-field">{children}</Field>
}
