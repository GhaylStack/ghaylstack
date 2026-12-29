export type SelectOption<T extends string = string> = {
    value: T;
    label: string;
    hint?: string;
};
export type SelectProps<T extends string = string> = {
    value: T | "";
    onChange: (value: T | "") => void;
    options: SelectOption<T>[];
    placeholder?: string;
    label?: string;
    className?: string;
    disabled?: boolean;
    minWidth?: string;
};

export function Select<T extends string = string>({ value, onChange, options, className, minWidth, placeholder, label, disabled }: SelectProps<T>) {
  return <select className={className} value={value} style={{ minInlineSize: minWidth }} disabled={disabled}
    aria-label={label ?? placeholder} onChange={e => onChange(e.currentTarget.value as T | "")}>
    {placeholder !== undefined && <option value="">{placeholder}</option>}
    {options.map(option => <option key={option.value} value={option.value} title={option.hint}>{option.label}</option>)}
  </select>
}
