import { AlertTriangle } from "lucide-react"
import { useLabels } from "@/lib/text"

type ErrorBandProps = {
    message: string;
    kind?: string;
};

export function ErrorBand({ message, kind }: ErrorBandProps) {
  const text = useLabels()
  return <div role="alert" className="error-band">
    <AlertTriangle size={17} aria-hidden="true" />
    <strong>{kind ?? text("errorBand.failure")}</strong>
    <span>{message}</span>
  </div>
}
