import { useId, useState, type FormEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/ui/Button'
import { NumericInput } from '@/ui/form/NumericInput'
import { Modal, ModalBody, ModalFooter } from '@/ui/Modal'
import { money, settleAmount, type AmountRequest } from './cartUi'
import { SQUARE_METER, squareMeters } from './units'
import styles from './cart.module.css'

/** What one unit of the length and width boxes is in meters. */
const SIDES = { m: 1, cm: 0.01 } as const
type SideUnit = keyof typeof SIDES

/**
 * "How much?" for a product sold by the square meter (a carpet, tiles, glass): the cashier types the length and the width and sees the
 * area and the price, or types the area itself when it is already known. The line keeps only the square meters.
 */
export function AreaDialog({ request }: { request: AmountRequest }) {
  const { t } = useTranslation('pos')
  const { product, unitPrice, notation, initial } = request

  const [sideUnit, setSideUnit] = useState<SideUnit>('m')
  const [length, setLength] = useState<number | null>(null)
  const [width, setWidth] = useState<number | null>(null)
  const [area, setArea] = useState<number | null>(initial?.displayValue ?? null)
  const [tried, setTried] = useState(false)
  const id = useId()

  const measure = (l: number | null, w: number | null, unit: SideUnit) => {
    setLength(l)
    setWidth(w)
    setSideUnit(unit)
    // One side alone says nothing yet: leave the area as it is until both are there.
    if (l !== null && w !== null) setArea(squareMeters(l * SIDES[unit], w * SIDES[unit]))
  }

  const typeArea = (value: number | null) => {
    setArea(value)
    // A typed area no longer comes from the two sides, so they must not keep claiming it does.
    if (length !== null || width !== null) {
      setLength(null)
      setWidth(null)
    }
  }

  const invalid = !(area !== null && area > 0)
  const showError = tried && invalid

  const submit = (event: FormEvent) => {
    event.preventDefault()
    if (invalid || area === null) {
      setTried(true)
      return
    }
    settleAmount({ weightOrVolume: area, displayValue: area, displayUnit: SQUARE_METER })
  }

  return (
    <Modal onClose={() => settleAmount(null)} width={460} title={product.name}>
      <form onSubmit={submit} noValidate>
        <ModalBody>
          <div className={styles.dialogForm}>
            <div className={styles.callout}>
              <span>{t('amountPricePer', { unit: SQUARE_METER })}</span>
              <strong dir="ltr">{money(unitPrice, notation)}</strong>
            </div>

            <div className={styles.sides}>
              <div className={styles.fieldGroup}>
                <label htmlFor={`${id}-length`} className={styles.fieldLabel}>
                  {t('amountLength')}
                </label>
                <NumericInput id={`${id}-length`} value={length} onChange={(v) => measure(v, width, sideUnit)} decimals={3} min={0} autoFocus selectOnFocus />
              </div>
              <span className={styles.times} aria-hidden="true">
                ×
              </span>
              <div className={styles.fieldGroup}>
                <label htmlFor={`${id}-width`} className={styles.fieldLabel}>
                  {t('amountWidth')}
                </label>
                <NumericInput id={`${id}-width`} value={width} onChange={(v) => measure(length, v, sideUnit)} decimals={3} min={0} selectOnFocus />
              </div>
              <select className={styles.select} value={sideUnit} onChange={(e) => measure(length, width, e.target.value as SideUnit)} aria-label={t('amountSideUnit')}>
                <option value="m">m</option>
                <option value="cm">cm</option>
              </select>
            </div>

            <div className={styles.fieldGroup}>
              <label htmlFor={`${id}-area`} className={styles.fieldLabel}>
                {t('amountArea')}
              </label>
              <NumericInput
                id={`${id}-area`}
                value={area}
                onChange={typeArea}
                decimals={3}
                min={0}
                suffix={SQUARE_METER}
                selectOnFocus
                aria-invalid={showError}
                aria-describedby={showError ? `${id}-error` : `${id}-hint`}
              />
              {showError ? (
                <p id={`${id}-error`} className={styles.fieldError} role="alert">
                  {t('amountAreaInvalid')}
                </p>
              ) : (
                <p id={`${id}-hint`} className={styles.hint}>
                  {t('amountAreaHint')}
                </p>
              )}
            </div>

            <div className={styles.callout} data-tone="total" aria-live="polite">
              <span>{t('amountTotal')}</span>
              <strong dir="ltr">{money(unitPrice * (area ?? 0), notation)}</strong>
            </div>
          </div>
        </ModalBody>
        <ModalFooter>
          <Button variant="ghost" onClick={() => settleAmount(null)}>
            {t('Cancel', { ns: 'common' })}
          </Button>
          <Button type="submit" variant="primary">
            {initial ? t('amountUpdate') : t('amountAdd')}
          </Button>
        </ModalFooter>
      </form>
    </Modal>
  )
}
