import {forwardRef} from "react";
export type InputProps = React.InputHTMLAttributes<HTMLInputElement>;
export const Input = forwardRef<HTMLInputElement,InputProps>(function Input(props,ref){return <input ref={ref} {...props}/>;});
