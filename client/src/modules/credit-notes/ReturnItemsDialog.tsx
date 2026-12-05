import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { isApiError } from '@/api/http'
import { Button } from '@/ui/Button'
import { ChipGroup } from '@/ui/ChipGroup'
import { Field } from '@/ui/form/Field'
import field from '@/ui/form/field.module.css'
import { FormError } from '@/ui/form/FormError'
import { NumericInput } from '@/ui/form/NumericInput'
import { formatMoney, formatQty } from '@/ui/format'
import { Modal, ModalBody, ModalFooter } from '@/ui/Modal'
import { toast } from '@/ui/toast'
import sales from '../_shared/sales.module.css'
import { REFUND_METHODS, useCreateCreditNote, type CreditNote, type ReceiptReturns, type RefundMethod, type ReturnableLine } from './api'
import styles from './creditNotes.module.css'

interface Props {
  returns: ReceiptReturns
  onClose: () => void
  onReturned?: (note: CreditNote) => void
}

interface LineState {
  quantity: number | null
  restock: boolean
}

const round2 = (v: number) => Math.round((v + Number.EPSILON) * 100) / 100

/** What returning `quantity` of a line gives back: all that is left exactly, else its share of what was paid (as the server works it out). */
export function refundOf(line: ReturnableLine, quantity: number): number {
  if (quantity <= 0) return 0
  if (quantity >= line.left) return line.amountLeft
  return round2((line.paid * quantity) / line.sold)
}

function defaultMethod(r: ReceiptReturns): RefundMethod {
  if (r.drawerOpen) return 'cash'
  if (r.hasCustomer) return 'account'
  return 'other'
}

/**
 * Picks what came back from a sale and how the money goes back. The return is dated today: it lowers today's sales and VAT and never
 * changes the day of the sale (which may already be filed). Units go back on the shelf unless "back on the shelf" is unticked (damaged).
 */
export function ReturnItemsDialog({ returns: r, onClose, onReturned }: Props) {
  const { t } = useTranslation(['creditNotes', 'common'])
  const create = useCreateCreditNote()
  const open = r.lines.filter((l) => l.left > 0)
  const [lines, setLines] = useState<Record<number, LineState>>(() => Object.fromEntries(open.map((l) => [l.receiptItemId, { quantity: null, restock: true }])))
  const [method, setMethod] = useState<RefundMethod>(defaultMethod(r))
  const [reason, setReason] = useState('')
  const [errors, setErrors] = useState<string[]>([])
  const money = (v: number) => formatMoney(v, r.currencyNotation)

  const stateOf = (id: number): LineState => lines[id] ?? { quantity: null, restock: true }
  const set = (id: number, patch: Partial<LineState>) => setLines((all) => ({ ...all, [id]: { ...(all[id] ?? { quantity: null, restock: true }), ...patch } }))
  const total = open.reduce((sum, l) => sum + refundOf(l, stateOf(l.receiptItemId).quantity ?? 0), 0)
  const picked = open.filter((l) => (stateOf(l.receiptItemId).quantity ?? 0) > 0)

  const methods = REFUND_METHODS.filter((m) => (m === 'account' ? r.hasCustomer : m === 'whish' ? r.hasWhishWallet : true))

  const submit = async () => {
    const problems: string[] = []
    if (picked.length === 0) problems.push(t('ErrNoLines'))
    if (picked.some((l) => (stateOf(l.receiptItemId).quantity ?? 0) > l.left)) problems.push(t('ErrTooMany'))
    if (!reason.trim()) problems.push(t('ErrReason'))
    if (method === 'cash' && !r.drawerOpen) problems.push(t('ErrDrawer'))
    setErrors(problems)
    if (problems.length) return
    try {
      const note = await create.mutateAsync({
        receiptId: r.receiptId,
        refundMethod: method,
        reason: reason.trim(),
        lines: picked.map((l) => ({ receiptItemId: l.receiptItemId, quantity: stateOf(l.receiptItemId).quantity ?? 0, restock: stateOf(l.receiptItemId).restock })),
      })
      toast.success(t('Created', { number: note.number, amount: money(note.total) }))
      onReturned?.(note)
      onClose()
    } catch (error) {
      setErrors([isApiError(error) ? error.message : t('common.actionFailed', { ns: 'common' })])
    }
  }

  return (
    <Modal onClose={onClose} width={760} title={t('ReturnTitle', { number: r.receiptNumber })}>
      <ModalBody>
        <div className={sales.dialog}>
          <FormError messages={errors} />
          <p className={sales.help}>{t('ReturnExplain')}</p>

          <div className={sales.scroll}>
            <table className={sales.lines}>
              <thead>
                <tr>
                  <th scope="col">{t('Item')}</th>
                  <th scope="col" data-align="center">
                    {t('Sold')}
                  </th>
                  <th scope="col" data-align="center">
                    {t('Left')}
                  </th>
                  <th scope="col" data-align="center">
                    {t('ReturnQty')}
                  </th>
                  <th scope="col" data-align="center">
                    {t('BackOnShelf')}
                  </th>
                  <th scope="col" data-align="end">
                    {t('Refund')}
                  </th>
                </tr>
              </thead>
              <tbody>
                {open.map((l) => {
                  const state = stateOf(l.receiptItemId)
                  return (
                    <tr key={l.receiptItemId}>
                      <td>
                        <strong>{l.productName}</strong>
                        {l.returned > 0 && <span className={sales.sku}>{t('AlreadyReturned', { qty: formatQty(l.returned) })}</span>}
                      </td>
                      <td data-align="center" className="tabular-nums">
                        {formatQty(l.sold)}
                        {l.unit && l.unit !== 'piece' ? ` ${l.unit}` : ''}
                      </td>
                      <td data-align="center" className="tabular-nums">
                        {formatQty(l.left)}
                      </td>
                      <td data-align="center">
                        <div className={styles.qty}>
                          <NumericInput
                            value={state.quantity}
                            onChange={(quantity) => set(l.receiptItemId, { quantity })}
                            decimals={l.byMeasure ? 3 : 0}
                            min={0}
                            max={l.left}
                            placeholder="0"
                            selectOnFocus
                            aria-label={t('ReturnQtyOf', { name: l.productName })}
                          />
                        </div>
                      </td>
                      <td data-align="center">
                        <input
                          type="checkbox"
                          checked={state.restock}
                          onChange={(e) => set(l.receiptItemId, { restock: e.target.checked })}
                          aria-label={t('BackOnShelfOf', { name: l.productName })}
                        />
                      </td>
                      <td data-align="end" className="tabular-nums">
                        {money(refundOf(l, state.quantity ?? 0))}
                      </td>
                    </tr>
                  )
                })}
              </tbody>
            </table>
          </div>

          <div className={styles.row}>
            <Button onClick={() => setLines(Object.fromEntries(open.map((l) => [l.receiptItemId, { quantity: l.left, restock: stateOf(l.receiptItemId).restock }])))}>
              {t('ReturnEverything')}
            </Button>
            <strong className={`${styles.total} tabular-nums`}>{t('RefundTotal', { amount: money(total) })}</strong>
          </div>

          <div className={styles.method}>
            <span className={styles.label}>{t('RefundMethod')}</span>
            <ChipGroup
              size="sm"
              aria-label={t('RefundMethod')}
              options={methods.map((m) => ({ value: m, label: t(`Method_${m}`) }))}
              value={method}
              onChange={(v) => setMethod(v as RefundMethod)}
            />
          </div>
          {method === 'cash' && !r.drawerOpen && <p className={sales.help} data-tone="danger">{t('ErrDrawer')}</p>}
          {method !== 'cash' && <p className={sales.help}>{t(`MethodHint_${method}`)}</p>}

          <Field label={t('Reason')} required>
            {(a11y) => (
              <textarea {...a11y} className={field.control} rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} placeholder={t('ReasonPlaceholder')} />
            )}
          </Field>
        </div>
      </ModalBody>
      <ModalFooter>
        <Button variant="ghost" onClick={onClose} disabled={create.isPending}>
          {t('Cancel')}
        </Button>
        <Button variant="primary" loading={create.isPending} disabled={picked.length === 0} onClick={() => void submit()}>
          {t('ConfirmReturn', { amount: money(total) })}
        </Button>
      </ModalFooter>
    </Modal>
  )
}
