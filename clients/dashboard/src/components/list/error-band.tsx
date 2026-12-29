import {AlertCircle} from "lucide-react";
export function ErrorBand({ message }: {
    message: string;
}): import("react").JSX.Element {
  return <div className="notice error" role="alert"><AlertCircle aria-hidden="true"/><span>{message}</span></div>;
}
