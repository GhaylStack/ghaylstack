import { Check, ChevronDown } from "lucide-react"
import { Button } from "./button"
import { DropdownMenu, DropdownMenuContent, DropdownMenuItem, DropdownMenuTrigger } from "./dropdown-menu"

export type SelectOption<T extends string = string> = {
    value: T;
    label: string;
    hint?: string;
};
export type SelectProps<T extends string = string> = {
    id?: string;
    value: T | "";
    onChange: (value: T | "") => void;
    options: SelectOption<T>[];
    placeholder?: string;
    label?: string;
    className?: string;
    disabled?: boolean;
    minWidth?: string;
};

export function Select<T extends string = string>({ id, value, onChange, options, className, minWidth, placeholder, label, disabled }: SelectProps<T>) {
  const choices = placeholder ? [{ value: "" as const, label: placeholder }, ...options] : options
  const current = choices.find(item => item.value === value)
  return <DropdownMenu>
    <DropdownMenuTrigger asChild>
      <Button id={id} variant="outline" className={className} disabled={disabled} style={{ minInlineSize: minWidth }}
        aria-label={label}>
        {current?.label || placeholder}<ChevronDown size={15} aria-hidden />
      </Button>
    </DropdownMenuTrigger>
    <DropdownMenuContent align="start">
      {choices.map(option => <DropdownMenuItem key={option.value} aria-current={option.value === value}
        title={"hint" in option ? option.hint : undefined} onSelect={() => onChange(option.value)}>
        {option.value === value && <Check size={15} aria-hidden />}{option.label}
      </DropdownMenuItem>)}
    </DropdownMenuContent>
  </DropdownMenu>
}
