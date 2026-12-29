export type ComboboxOption = {
    value: string;
    label: string;
    prefix?: React.ReactNode;
    hint?: string;
};
type Variant = "filter" | "field";

import {useState,useId} from "react";
import {useTranslation} from "react-i18next";
import {X} from "lucide-react";
import {cn} from "@/lib/cn";
export function Combobox({ label, value, onChange, options, placeholder, searchable, clearable, emptyOptionLabel, variant, align, disabled, id, className, }: {
    label: string;
    value: string | null;
    onChange: (value: string | null) => void;
    options: ComboboxOption[];
    placeholder?: string;
    searchable?: boolean;
    clearable?: boolean;
    emptyOptionLabel?: string;
    variant?: Variant;
    align?: "start" | "end" | "center";
    disabled?: boolean;
    required?: boolean;
    id?: string;
    className?: string;
}): import("react").JSX.Element {
  const {t} = useTranslation();
  const [filter,setFilter] = useState("");
  const [show,setShow] = useState(false);
  const [active,setActive] = useState(0);
  const uid = useId();
  const input = id ?? uid;
  const selected = options.find(item => item.value === value);
  const list = options.filter(item => (item.label+" "+(item.hint ?? "")).toLowerCase().includes(filter.trim().toLowerCase()));
  function pick(next:string|null) { onChange(next); setShow(false); setFilter(""); }
  return <div className={cn("combo",className)} data-align={align} data-kind={variant}
    onBlur={event => { if (!event.currentTarget.contains(event.relatedTarget)) { setShow(false); setFilter(""); } }}>
    <input id={input} aria-label={label} role="combobox" aria-expanded={show}
      aria-controls={uid+"-list"} aria-autocomplete="list"
      aria-activedescendant={show && list[active] ? uid+"-"+active : undefined}
      readOnly={searchable === false} disabled={disabled} autoComplete="off"
      onFocus={() => setShow(true)} onClick={() => setShow(true)}
      value={show ? filter : selected?.label ?? ""}
      placeholder={placeholder || emptyOptionLabel || t("list.selectLabel",{label})}
      onChange={event => {setFilter(event.target.value);setActive(0);setShow(true);}}
      onKeyDown={event => {
        if (event.key === "Escape" && show) {event.stopPropagation();setShow(false);setFilter("");}
        if (event.key === "ArrowDown" || event.key === "ArrowUp") {
          event.preventDefault();setShow(true);
          setActive(Math.max(0,Math.min(list.length-1,active+(event.key === "ArrowDown" ? 1 : -1))));
        }
        if (event.key === "Enter" && show && list[active]) {event.preventDefault();pick(list[active].value);}
      }}/>
    {value && clearable !== false && <button type="button" disabled={disabled} className="icon inset" onClick={() => pick(null)}
      aria-label={t("list.clearLabel",{label})}><X/></button>}
    <div role="listbox" hidden={!show} id={uid+"-list"} aria-label={label} className="options">
      {list.map((option,index) => <button type="button" role="option" className={index===active ? "active" : ""}
        aria-selected={option.value===value} key={option.value} id={uid+"-"+index}
        onMouseDown={event => event.preventDefault()} onClick={() => pick(option.value)}>
        {option.prefix}<bdi>{option.label}</bdi>{option.hint && <small>{option.hint}</small>}</button>)}
      {!list.length && <span>{t("list.noMatches")}</span>}
    </div>
  </div>;
}
