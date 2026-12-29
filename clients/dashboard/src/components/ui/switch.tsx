import * as React from "react";
type SwitchProps = {
    checked: boolean;
    onCheckedChange: (checked: boolean) => void;
    disabled?: boolean;
    id?: string;
    "aria-label"?: string;
    "aria-labelledby"?: string;
};

export const Switch = React.forwardRef<HTMLButtonElement,SwitchProps>(function Switch({checked,onCheckedChange,...props},ref) {
  return <button {...props} ref={ref} type="button" role="switch" className="switch" aria-checked={checked} onClick={() => onCheckedChange(!checked)}><span/></button>;
});
