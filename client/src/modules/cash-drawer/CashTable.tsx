import { useTranslation } from 'react-i18next'
import type { DrawerCash } from './api'
import { money, signedMoney } from './money'
import styles from './cashDrawer.module.css'

/** The drawer in each of its currencies, side by side: what it opened with, what came in and went out, what should be there - and, once counted, what was. */
export function CashTable({ cash, label }: { cash: DrawerCash[]; label: string }) {
  const { t } = useTranslation('cashDrawer')
  const counted = cash.some((c) => c.actual !== null && c.actual !== undefined)
  const rows: { label: string; figure: (c: DrawerCash) => string; total?: boolean; tone?: (c: DrawerCash) => string }[] = [
    { label: t('OpeningCash'), figure: (c) => money(c.opening, c.notation) },
    { label: t('CashSales'), figure: (c) => signedMoney(c.sales, c.notation) },
    { label: t('CashDrops'), figure: (c) => money(-c.drops, c.notation) },
    { label: t('ExpectedCash'), figure: (c) => money(c.expected, c.notation), total: true },
    ...(counted
      ? [
          { label: t('ActualCash'), figure: (c: DrawerCash) => money(c.actual ?? 0, c.notation), total: true },
          {
            label: t('CashDifference'),
            figure: (c: DrawerCash) => signedMoney(c.difference ?? 0, c.notation),
            total: true,
            tone: (c: DrawerCash) => ((c.difference ?? 0) > 0 ? styles.gain! : (c.difference ?? 0) < 0 ? styles.loss! : ''),
          },
        ]
      : []),
  ]
  return (
    <div className={styles.cashScroll}>
      <table className={styles.cashTable} aria-label={label}>
        <thead>
          <tr>
            <td />
            {cash.map((c) => (
              <th key={c.currencyId} scope="col">
                {c.code || c.notation}
              </th>
            ))}
          </tr>
        </thead>
        <tbody>
          {rows.map((row) => (
            <tr key={row.label} data-total={row.total || undefined}>
              <th scope="row">{row.label}</th>
              {cash.map((c) => (
                <td key={c.currencyId} className={`tabular-nums ${row.tone?.(c) ?? ''}`}>
                  {row.figure(c)}
                </td>
              ))}
            </tr>
          ))}
        </tbody>
      </table>
    </div>
  )
}
