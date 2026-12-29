import { MoneyAmount } from "@/components/ui/money-amount"
import { useLabels } from "@/lib/text"

type Amount = { currency: string, amount: number }
export function Amounts({ rows, average }: { rows: Amount[], average?: boolean }) {
  const text = useLabels()
  const values = new Map<string, number[]>()
  for (const { currency, amount } of rows) {
    const code = currency.toUpperCase()
    const amounts = values.get(code) ?? []
    amounts.push(amount)
    values.set(code, amounts)
  }
  if (!values.size) return <>—</>
  return <span className="currency-breakdown" title={values.size > 1 ? text("regional.mixedCurrencies") : undefined}>
    {Array.from(values, ([currency, amounts]) => {
      const total = amounts.reduce((sum, value) => sum + value, 0)
      return <MoneyAmount key={currency} amount={average ? total / amounts.length : total} currency={currency} />
    })}
  </span>
}
