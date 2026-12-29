export type SelectOption<T extends string = string> = {
    value: T;
    label: string;
    hint?: string;
};
type SelectProps<T extends string = string> = {
    value: T | "";
    onValueChange: (value: T | "") => void;
    options: SelectOption<T>[];
    emptyLabel?: string;
    id?: string;
    disabled?: boolean;
    className?: string;
    "aria-invalid"?: boolean | "true" | "false";
    "aria-describedby"?: string;
};

export function Select<T extends string = string>({ value, onValueChange, options, emptyLabel, ...props }: SelectProps<T>) {
  return <select {...props} value={value} onChange={e => onValueChange(e.target.value as T | "")}>
    {emptyLabel !== undefined && <option value="">{emptyLabel}</option>}
    {options.map(item => <option key={item.value} value={item.value} title={item.hint}>{item.label}</option>)}
  </select>
}
