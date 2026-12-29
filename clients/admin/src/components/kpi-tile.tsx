import { Stat } from "./list/stat"

type KpiTileProps = {
    label: string;
    value: React.ReactNode;
    subtitle?: React.ReactNode;
    className?: string;
};

export function KpiTile({ label, value, subtitle, className }: KpiTileProps) {
  return <Stat label={label} value={value} hint={subtitle} className={className} />
}
