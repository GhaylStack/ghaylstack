import { ChevronLeft, ChevronRight } from "lucide-react"
import { Button } from "@/components/ui/button"
import { useLabels } from "@/lib/text"

type PaginationProps = {
    page: number;
    totalPages: number;
    totalCount: number;
    shown: number;
    fetching?: boolean;
    hasPrev: boolean;
    hasNext: boolean;
    onPrev: () => void;
    onNext: () => void;
    noun?: string;
};

export function Pagination({ page, totalPages, totalCount, shown, fetching, hasPrev, hasNext, onPrev, onNext, noun }: PaginationProps) {
  const text = useLabels()
  const item = noun ?? text("pagination.items")
  return <div className="pagination">
    <small aria-live="polite">{text("pagination.showing", {
      shown, total: totalCount, noun: item, page, pages: Math.max(1, totalPages),
    })}</small>
    <div className="inline">
      <Button variant="outline" size="sm" onClick={onPrev} disabled={fetching || !hasPrev}>
        <ChevronLeft className="mirror" size={15} />{text("pagination.previous")}
      </Button>
      <Button variant="outline" size="sm" onClick={onNext} disabled={fetching || !hasNext}>
        {text("pagination.next")}<ChevronRight className="mirror" size={15} />
      </Button>
    </div>
  </div>
}
