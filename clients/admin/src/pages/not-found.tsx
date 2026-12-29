import { Link, useLocation, useNavigate } from "react-router-dom"
import { EmptyState } from "@/components/empty-state"
import { Button } from "@/components/ui/button"
import { useLabels } from "@/lib/text"

export function NotFoundPage() {
  const text = useLabels()
  const { pathname } = useLocation()
  const navigate = useNavigate()
  return <EmptyState kicker={text("notFound.requested") + " · " + pathname} title={text("notFound.title")}
    description={text("notFound.body")} action={<div className="inline">
      <Button variant="outline" onClick={() => navigate(-1)}>{text("notFound.goBack")}</Button>
      <Link to="/">{text("notFound.backHome")}</Link>
    </div>} />
}
