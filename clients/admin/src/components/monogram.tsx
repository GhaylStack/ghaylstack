import { Avatar } from "./ui/avatar"

type Size = "sm" | "md" | "lg";
export type MonogramProps = {
    seed: string;
    firstName?: string | null;
    lastName?: string | null;
    fallback?: string | null;
    size?: Size;
    className?: string;
};

export function Monogram({ seed, firstName, lastName, fallback, size, className }: MonogramProps) {
  const name = [firstName, lastName].filter(Boolean).join(" ") || fallback || seed
  return <Avatar name={name} size={size} className={className} />
}
