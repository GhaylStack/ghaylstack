import { LoaderCircle } from "lucide-react"
import { cn } from "@/lib/cn"
import { useLabels } from "@/lib/text"

type LoadingRowProps = {
    className?: string;
    label?: string;
};

export function LoadingRow({ className, label }: LoadingRowProps) {
  const text = useLabels()
  return <div className={cn("loading", className)} role="status" aria-live="polite">
    <LoaderCircle size={18} className="spin" aria-hidden="true" />{label || text("loading.label")}
  </div>
}
