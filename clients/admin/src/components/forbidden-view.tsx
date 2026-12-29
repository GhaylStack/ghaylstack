import { ShieldAlert } from "lucide-react"
import { Link } from "react-router-dom"
import { useLabels } from "@/lib/text"
import { EmptyState } from "./empty-state"

type ForbiddenViewProps = {
    missing?: string[];
};

export function ForbiddenView({ missing }: ForbiddenViewProps) {
  const text = useLabels()
  return <EmptyState icon={ShieldAlert} kicker={text("forbidden.kicker")} title={text("forbidden.title")}
    description={<>{text("forbidden.description")}
      {!!missing?.length && <div><small>{text("forbidden.missing")}</small>
        {missing.map(grant => <code key={grant} dir="ltr">{grant}</code>)}</div>}
    </>} action={<Link to="/">{text("forbidden.overview")}</Link>} />
}
