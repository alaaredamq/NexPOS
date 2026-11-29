import { useId, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { isApiError } from '@/api/http'
import { Permissions } from '@/api/permissions'
import { useCan } from '@/core/permissions/permissions'
import { Button } from '@/ui/Button'
import { formatDate, formatQty } from '@/ui/format'
import { NumericInput } from '@/ui/form/NumericInput'
import { Loader } from '@/ui/Loader'
import { StatusBadge } from '@/ui/StatusBadge'
import { toast } from '@/ui/toast'
import { useAddExpiryBatch, useProductExpiry, useSetBatchQuantity, type ExpiryBatch } from './api'
import { statusTone, useDaysLeftText } from './ExpiryPage'
import styles from './expiry.module.css'

/**
 * A product's stock by expiry date, on the product page: each date with the units left (earliest first), the units with no date, and - for
 * someone who can edit products - giving a date to undated units or correcting a batch. Stock itself never changes here.
 */
export function ProductExpiryCard({ productId, cardClassName, titleClassName }: { productId: number; cardClassName?: string; titleClassName?: string }) {
  const { t } = useTranslation('expiry')
  const expiry = useProductExpiry(productId)
  const canEdit = useCan(Permissions.Products_Edit)
  const daysLeft = useDaysLeftText()
  const add = useAddExpiryBatch(productId)
  const setQuantity = useSetBatchQuantity()
  const [date, setDate] = useState('')
  const [quantity, setNewQuantity] = useState<number | null>(null)
  const [editing, setEditing] = useState<{ id: number; quantity: number | null } | null>(null)
  const dateId = useId()

  if (expiry.isPending) return <Loader size="sm" tone="muted" />
  if (expiry.isError) return null
  const e = expiry.data

  const assign = async () => {
    if (!date || !quantity) return
    try {
      await add.mutateAsync({ expiryDate: date, quantity })
      setDate('')
      setNewQuantity(null)
      toast.success(t('DateGiven'))
    } catch (err) {
      toast.error(isApiError(err) ? err.message : t('SaveFailed'))
    }
  }

  const correct = async (batch: ExpiryBatch) => {
    if (editing?.quantity == null) return
    try {
      await setQuantity.mutateAsync({ batchId: batch.id, quantity: editing.quantity })
      setEditing(null)
    } catch (err) {
      toast.error(isApiError(err) ? err.message : t('SaveFailed'))
    }
  }

  return (
    <section className={cardClassName} aria-labelledby="product-expiry">
      <h2 className={titleClassName} id="product-expiry">
        {t('CardTitle')}
      </h2>
      {e.batches.length === 0 ? (
        <p className={styles.muted}>{t('NoDates')}</p>
      ) : (
        <ul className={styles.batches}>
          {e.batches.map((b) => (
            <li key={b.id} className={styles.batch}>
              <span className={styles.batchInfo}>
                <strong>{formatDate(b.expiryDate)}</strong>
                <StatusBadge tone={statusTone(b.status)} label={daysLeft(b.daysLeft)} />
              </span>
              {editing?.id === b.id ? (
                <span className={styles.form}>
                  <span className={styles.qty}>
                    <NumericInput value={editing.quantity} onChange={(v) => setEditing({ id: b.id, quantity: v })} decimals={3} min={0} aria-label={t('UnitsLeft')} />
                  </span>
                  <Button variant="primary" onClick={() => void correct(b)} loading={setQuantity.isPending} disabled={editing.quantity == null}>
                    {t('Save')}
                  </Button>
                  <Button variant="ghost" onClick={() => setEditing(null)}>
                    {t('Cancel')}
                  </Button>
                </span>
              ) : (
                <span className={styles.batchInfo}>
                  <span>{t('UnitsCount', { qty: formatQty(b.quantity) })}</span>
                  {canEdit && (
                    <Button variant="ghost" onClick={() => setEditing({ id: b.id, quantity: b.quantity })}>
                      {t('Correct')}
                    </Button>
                  )}
                </span>
              )}
            </li>
          ))}
        </ul>
      )}
      <p className={styles.muted}>{t('Undated', { qty: formatQty(e.undated) })}</p>

      {canEdit && e.undated > 0 && (
        <div className={styles.form}>
          <label className={styles.field} htmlFor={dateId}>
            {t('GiveDate')}
            <input id={dateId} type="date" className={styles.dateInput} value={date} onChange={(ev) => setDate(ev.target.value)} />
          </label>
          <span className={`${styles.field} ${styles.qty}`}>
            {t('HowMany')}
            <NumericInput value={quantity} onChange={setNewQuantity} decimals={3} min={0} max={e.undated} aria-label={t('HowMany')} />
          </span>
          <Button onClick={() => void assign()} loading={add.isPending} disabled={!date || !quantity || quantity > e.undated}>
            {t('AddDate')}
          </Button>
        </div>
      )}
    </section>
  )
}
