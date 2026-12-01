import { useId, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { http, isApiError } from '@/api/http'
import { Button } from '@/ui/Button'
import { NumericInput } from '@/ui/form/NumericInput'
import { Modal, ModalBody, ModalFooter } from '@/ui/Modal'
import { toast } from '@/ui/toast'
import { saveDownload } from '../../_shared/receiptActions'
import { CustomerPicker } from '../customer/CustomerPicker'
import { useCartStore, type PosCartInput } from '../store/cartStore'
import styles from './cart.module.css'

interface Props {
  /** The cart as it would be sold. */
  input: PosCartInput
  notation: string
  onClose: () => void
}

/**
 * A proforma invoice of the cart: the same prices checkout would charge, printed or as a PDF for the customer to take away before buying.
 * Nothing is saved, no stock or money moves, and the cart stays as it is.
 */
export function ProformaDialog({ input, notation, onClose }: Props) {
  const { t } = useTranslation('pos')
  const customerId = useCartStore((s) => s.customerId)
  const setCustomerId = useCartStore((s) => s.setCustomerId)
  const [days, setDays] = useState<number | null>(7)
  const [notes, setNotes] = useState('')
  const [busy, setBusy] = useState<'print' | 'pdf' | null>(null)
  const [error, setError] = useState<string | null>(null)
  const daysId = useId()
  const notesId = useId()

  const valid = days !== null && days >= 1 && days <= 365
  const body = () => ({ cart: input, customerId, validDays: days ?? 7, notes: notes.trim() || null })

  const pdf = async () => {
    setBusy('pdf')
    setError(null)
    try {
      saveDownload(await http.downloadPost('/pos/proforma/pdf', body()), 'proforma.pdf')
      onClose()
    } catch (e) {
      setError(isApiError(e) ? e.message : t('proformaFailed'))
    } finally {
      setBusy(null)
    }
  }

  const print = async () => {
    setBusy('print')
    setError(null)
    try {
      const result = await http.post<{ printed: boolean; message: string }>('/pos/proforma/print', body())
      if (result.printed) {
        toast.success(result.message, 2500)
        onClose()
      } else {
        // The printer is not there: say so, and leave the PDF one click away.
        setError(result.message)
      }
    } catch (e) {
      setError(isApiError(e) ? e.message : t('proformaFailed'))
    } finally {
      setBusy(null)
    }
  }

  return (
    <Modal onClose={busy ? () => undefined : onClose} width={440} title={t('proformaTitle')}>
      <ModalBody>
        <div className={styles.dialogForm}>
          <p className={styles.hint}>{t('proformaHint')}</p>
          {error && (
            <div role="alert" className={styles.notice} data-tone="error">
              {error}
            </div>
          )}
          <CustomerPicker customerId={customerId} onChange={(id) => setCustomerId(id)} notation={notation} disabled={busy !== null} />
          <div className={styles.fieldGroup}>
            <label htmlFor={daysId} className={styles.fieldLabel}>
              {t('proformaValidDays')}
            </label>
            <NumericInput id={daysId} value={days} onChange={setDays} decimals={0} min={1} max={365} disabled={busy !== null} aria-invalid={!valid} />
          </div>
          <div className={styles.fieldGroup}>
            <label htmlFor={notesId} className={styles.fieldLabel}>
              {t('notesOptional')}
            </label>
            <textarea id={notesId} className={styles.textarea} value={notes} maxLength={500} rows={2} onChange={(e) => setNotes(e.target.value)} disabled={busy !== null} />
          </div>
        </div>
      </ModalBody>
      <ModalFooter>
        <Button variant="ghost" onClick={onClose} disabled={busy !== null}>
          {t('Cancel', { ns: 'common' })}
        </Button>
        <Button onClick={() => void pdf()} loading={busy === 'pdf'} disabled={!valid || busy !== null}>
          {t('downloadPdf')}
        </Button>
        <Button variant="primary" onClick={() => void print()} loading={busy === 'print'} disabled={!valid || busy !== null}>
          {t('proformaPrint')}
        </Button>
      </ModalFooter>
    </Modal>
  )
}
