import {useTranslation} from "react-i18next";
import {regionalMoney} from "@/lib/regional";
export function MoneyAmount({amount,currency}:{amount:number;currency:string}) {
  const {i18n} = useTranslation();
  return <bdi dir="ltr" className="money" data-currency={currency}>{regionalMoney(amount,currency,i18n.language)}</bdi>;
}
