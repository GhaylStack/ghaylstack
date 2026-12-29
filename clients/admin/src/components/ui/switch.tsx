import { forwardRef } from "react"

type SwitchProps = {
    checked: boolean;
    onCheckedChange: (checked: boolean) => void;
    disabled?: boolean;
    id?: string;
    "aria-label"?: string;
    "aria-labelledby"?: string;
};

export const Switch = forwardRef<HTMLButtonElement, SwitchProps>(
  function Switch({ checked, onCheckedChange, ...props }, ref) {
    return <button className="switch" {...props} type="button" role="switch" aria-checked={checked}
      ref={ref} onClick={() => onCheckedChange(!checked)}><span /></button>
  },
)
