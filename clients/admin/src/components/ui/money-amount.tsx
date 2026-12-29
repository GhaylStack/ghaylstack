import { useTranslation } from "react-i18next"
import { formatCurrency } from "@/lib/format"
import { omrNumber } from "@/lib/regional"

export function MoneyAmount({ amount, currency }: { amount: number, currency: string }) {
  const { i18n } = useTranslation()
  const code = currency.toUpperCase()
  return <bdi dir="ltr" className="money" data-currency={code}>
    {code === "OMR" ? <><span>{code}</span>{" "}<span>{omrNumber(amount, i18n.resolvedLanguage)}</span></> :
      formatCurrency(amount, code, i18n.resolvedLanguage)}
  </bdi>
}
