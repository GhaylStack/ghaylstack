import { AlertCircle } from "lucide-react"
import { Link, isRouteErrorResponse, useRouteError } from "react-router-dom"
import { useLabels } from "@/lib/text"
import { Button } from "./ui/button"
import { EmptyState } from "./empty-state"

export function RouteError() {
  const error = useRouteError()
  const text = useLabels()
  return <main>
    <EmptyState icon={AlertCircle} kicker={text("routeError.routeError")} title={text("routeError.unexpected")}
      description={isRouteErrorResponse(error) ? error.status + " " + error.statusText : undefined}
      action={<div className="inline">
        <Link to="/">{text("routeError.returnOverview")}</Link>
        <Button onClick={() => location.reload()}>{text("routeError.reload")}</Button>
      </div>} />
  </main>
}
