export function Field({ id, label, hint, required, children, }: {
    id: string;
    label: string;
    hint?: string;
    required?: boolean;
    children: React.ReactNode;
}): import("react").JSX.Element {
  return <div className="field">
    <label htmlFor={id}>{label} {required && <span aria-hidden="true" className="danger">{"*"}</span>}</label>
    {children}{hint && <small>{hint}</small>}
  </div>;
}
