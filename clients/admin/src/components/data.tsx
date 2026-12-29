import type { ReactNode } from "react"
import { Link, type LinkProps } from "react-router-dom"
import type { UseQueryResult } from "@tanstack/react-query"
import { ApiRequestError } from "@/lib/api-client"
import type { PagedResponse } from "@/lib/api-types"
import { useLabels } from "@/lib/text"
import { ForbiddenView } from "./forbidden-view"
import { EmptyState } from "./empty-state"
import { LoadingRow, Pagination } from "./list"
import { Failure } from "./controls"

type ReadProps<T> = {
  query: UseQueryResult<T>, loading?: string, failure?: string, children: (data: T) => ReactNode,
}

export function Read<T>({ query, loading, failure, children }: ReadProps<T>) {
  const text = useLabels()
  if (query.isPending) return <LoadingRow label={loading} />
  if (query.isError) {
    if (query.error instanceof ApiRequestError && query.error.status === 403) return <ForbiddenView />
    if (query.error instanceof ApiRequestError && query.error.status === 404) {
      const missing = query.error.problem?.detail
      return <EmptyState title={text("notFound.title")}
        description={missing ? <span role="alert">{missing}</span> : text("notFound.body")} />
    }
    return <Failure error={query.error} label={failure} retry={() => void query.refetch()} />
  }
  return <>{children(query.data)}</>
}

// Row actions remain addressable for copying and opening in a new tab. A
// keyboard user can also activate the action with Space, as on other buttons.
export function RowAction(props: LinkProps) {
  return <Link {...props} role="button" onKeyDown={event => {
    if (event.key === " ") {
      event.preventDefault()
      if (!event.repeat) event.currentTarget.click()
    }
  }} />
}

type GridProps<T> = {
  items: readonly T[], columns: readonly string[], keyOf: (item: T) => string,
  render: (item: T) => ReactNode[], empty: ReactNode, title: string,
}

export function Grid<T>({ items, columns, keyOf, render, empty, title }: GridProps<T>) {
  if (!items.length) return <>{empty}</>
  return <div className="grid-wrap" role="region" aria-label={title}>
    <table aria-label={title}>
      <thead><tr>{columns.map((name, i) => <th key={i} scope="col">{name}</th>)}</tr></thead>
      <tbody>{items.map(row => <tr key={keyOf(row)}>
        {render(row).map((cell, col) => <td key={col} data-label={columns[col]}>{cell ?? "—"}</td>)}
      </tr>)}</tbody>
    </table>
  </div>
}

export function Pager<T>({ result, move, noun }: { result: PagedResponse<T>, move: (n: number) => void, noun?: string }) {
  return <Pagination page={result.pageNumber} shown={result.items.length} totalCount={result.totalCount}
    totalPages={result.totalPages} hasPrev={result.hasPrevious} hasNext={result.hasNext} noun={noun}
    onPrev={() => move(result.pageNumber - 1)} onNext={() => move(result.pageNumber + 1)} />
}

export function Facts({ rows }: { rows: [string, ReactNode][] }) {
  return <dl className="facts">
    {rows.map(([name, value], i) => <div key={i}><dt>{name}</dt><dd>{value ?? "—"}</dd></div>)}
  </dl>
}
