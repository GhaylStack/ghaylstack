import {useState,type InputHTMLAttributes} from "react";
import {Eye,EyeOff} from "lucide-react";
import {useTranslation} from "react-i18next";
export function Password({id,label,extra,...props}:InputHTMLAttributes<HTMLInputElement> & {id:string;label:string;extra?:React.ReactNode}) {
  const [visible,setVisible] = useState(false);
  const {t} = useTranslation("auth");
  return <div className="field">
    <div className="apart"><label htmlFor={id}>{label}</label>{extra}</div>
    <div className="input-action"><input {...props} id={id} type={visible ? "text" : "password"} dir="ltr"/>
      <button className="icon inset" type="button" aria-controls={id} aria-pressed={visible}
        aria-label={t(visible ? "login.hidePassword" : "login.showPassword")} onClick={()=>setVisible(!visible)}>
        {visible ? <EyeOff/> : <Eye/>}</button></div>
  </div>;
}
