import { useId } from 'react'
import { useTranslation } from 'react-i18next'
import { ChipGroup } from '@/ui/ChipGroup'
import { NumericInput } from '@/ui/form/NumericInput'
import { money } from '../cart/cartUi'
import { changeCurrencies, decimalsOf, moneyParts, restIn, type CashCurrency, type ChangeMode, type Received } from './cash'
import { tenderSuggestions } from './tender'
import styles from './checkout.module.css'

interface Props {
  label: string
  /** The currencies the drawer keeps, plus the sale's own. One field each. */
  currencies: CashCurrency[]
  sale: CashCurrency
  /** What the cash should come to, in the sale's currency. */
  due: number
  received: Received
  onReceived: (received: Received) => void
  /** Still missing, in the sale's currency. */
  short: number
  /** What goes back, per currency id. */
  change: Record<number, number>
  mode: ChangeMode
  onMode: (mode: ChangeMode) => void
  /** The cashier typed how much of the change goes back in the strong currency; null follows the mode again. */
  onStrongNotes: (amount: number | null) => void
  /** Part paid now: no quick amounts and no change, the rest goes on the customer's account. */
  partial: boolean
  disabled: boolean
}

/**
 * Cash handed over, in dollars and pounds together, and how the change goes back. With one currency it is the field it always was. The
 * change starts as whole dollars plus the rest in pounds; the cashier can switch it, or type the dollars there are in the drawer.
 */
export function CashTender({ label, currencies, sale, due, received, onReceived, short, change, mode, onMode, onStrongNotes, partial, disabled }: Props) {
  const { t } = useTranslation('pos')
  const id = useId()
  const many = currencies.length > 1
  const untouched = currencies.every((c) => (received[c.id] ?? null) === null)
  const [strong, weak] = changeCurrencies(currencies)
  const owesChange = currencies.some((c) => (change[c.id] ?? 0) > 0)
  const set = (currency: CashCurrency, amount: number | null) => onReceived({ ...received, [currency.id]: amount })

  return (
    <div className={styles.fieldGroup} role={many ? 'group' : undefined} aria-labelledby={many ? `${id}-label` : undefined}>
      {many ? (
        <span id={`${id}-label`} className={styles.fieldLabel}>
          {label}
        </span>
      ) : (
        <label htmlFor={`${id}-${sale.id}`} className={styles.fieldLabel}>
          {label}
        </label>
      )}
      <div className={styles.tenders}>
        {currencies.map((c) => (
          <NumericInput
            key={c.id}
            id={`${id}-${c.id}`}
            value={received[c.id] ?? null}
            onChange={(amount) => set(c, amount)}
            decimals={decimalsOf(c)}
            padDecimals
            min={0}
            prefix={c.notation}
            selectOnFocus
            disabled={disabled}
            aria-label={many ? `${label} ${c.code}` : undefined}
            // What it would take in this currency alone, until something is typed.
            placeholder={untouched ? money(restIn(c, sale, due), c.notation) : undefined}
          />
        ))}
      </div>

      {!partial && (
        <div className={styles.chips}>
          {many && short > 0
            ? // Some is on the counter: one tap adds what is missing, in either currency.
              currencies.map((c) => {
                const rest = restIn(c, sale, short)
                return (
                  <button key={c.id} type="button" className={styles.chip} onClick={() => set(c, (received[c.id] ?? 0) + rest)} disabled={disabled}>
                    + {money(rest, c.notation)}
                  </button>
                )
              })
            : tenderSuggestions(due).map((figure) => (
                <button key={figure} type="button" className={styles.chip} onClick={() => onReceived({ [sale.id]: figure })} disabled={disabled}>
                  {figure === due ? t('cashExact') : money(figure, sale.notation)}
                </button>
              ))}
        </div>
      )}

      {!partial && (
        <div className={styles.callout} data-tone={short > 0 ? 'short' : owesChange ? 'change' : undefined} aria-live="polite">
          <span>{short > 0 ? t('receivedShort') : t('changeDue')}</span>
          <strong dir="ltr">
            {short > 0
              ? money(short, sale.notation)
              : moneyParts(currencies.map((c) => ({ amount: change[c.id] ?? 0, notation: c.notation }))) || money(0, sale.notation)}
          </strong>
        </div>
      )}

      {!partial && owesChange && strong && weak && (
        <div className={styles.changeSplit}>
          <ChipGroup
            aria-label={t('changeIn')}
            size="sm"
            value={mode}
            onChange={(next) => onMode(next as ChangeMode)}
            options={[
              { value: 'both', label: `${strong.code} + ${weak.code}` },
              { value: 'strong', label: t('changeAllIn', { currency: strong.code }) },
              { value: 'weak', label: t('changeAllIn', { currency: weak.code }) },
            ]}
          />
          <NumericInput
            value={change[strong.id] ?? 0}
            onChange={onStrongNotes}
            decimals={decimalsOf(strong)}
            min={0}
            prefix={strong.notation}
            selectOnFocus
            disabled={disabled}
            aria-label={t('changeInCurrency', { currency: strong.code })}
          />
        </div>
      )}
    </div>
  )
}
