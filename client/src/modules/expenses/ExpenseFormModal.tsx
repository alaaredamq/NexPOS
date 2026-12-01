import { useId, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { isApiError } from '@/api/http'
import { useSession } from '@/core/auth/useSession'
import { Button } from '@/ui/Button'
import { ChipGroup } from '@/ui/ChipGroup'
import { Field } from '@/ui/form/Field'
import field from '@/ui/form/field.module.css'
import { FormError } from '@/ui/form/FormError'
import { NumericInput } from '@/ui/form/NumericInput'
import { toDateInputValue } from '@/ui/format'
import { Modal, ModalBody, ModalFooter } from '@/ui/Modal'
import { Select } from '@/ui/Select'
import { toast } from '@/ui/toast'
import { useDrawerStatus } from '../cash-drawer/useDrawerStatus'
import { PAID_FROM, useCreateExpense, useExpenseOptions, vatInside, type Expense, type ExpensePaidFrom } from './api'
import styles from './expenses.module.css'

const today = () => toDateInputValue(new Date())

/**
 * A new expense. Cash paid at the counter comes out of the drawer (a cash drop, so the drawer still balances), a Whish payment out of
 * the Whish wallet; bank and other are recorded only. A VAT-registered shop also types the VAT on the bill, which counts as VAT paid
 * in the VAT return.
 */
export function ExpenseFormModal({ onClose, onSaved }: { onClose: () => void; onSaved?: (expense: Expense) => void }) {
  const { t } = useTranslation(['expenses', 'common'])
  const options = useExpenseOptions()
  const create = useCreateExpense()
  const drawer = useDrawerStatus()
  const { vat: shopVat } = useSession()
  const listId = useId()

  const [date, setDate] = useState(today)
  const [category, setCategory] = useState('')
  const [payee, setPayee] = useState('')
  const [amount, setAmount] = useState<number | null>(null)
  const [currencyChoice, setCurrency] = useState<number | null>(null)
  const [paidFromChoice, setPaidFrom] = useState<ExpensePaidFrom | null>(null)
  const [vat, setVat] = useState<number | null>(null)
  const [payeeVatNumber, setPayeeVatNumber] = useState('')
  const [reference, setReference] = useState('')
  const [notes, setNotes] = useState('')
  const [errors, setErrors] = useState<string[]>([])

  const data = options.data
  const currencyId = currencyChoice ?? data?.defaultCurrencyId ?? null
  const currency = data?.currencies.find((c) => c.id === currencyId)
  // Cash at the counter is the usual case: the drawer while it is open, otherwise "other" until the person picks.
  const paidFrom: ExpensePaidFrom = paidFromChoice ?? (drawer.isOpen ? 'drawer' : 'other')

  const paidLabel = (p: ExpensePaidFrom) => t(`PaidFrom_${p}`)

  const validate = (): string[] => {
    const problems: string[] = []
    if (!category.trim()) problems.push(t('ErrCategory'))
    if (!amount || amount <= 0) problems.push(t('ErrAmount'))
    if (!date || date > today()) problems.push(t('ErrDate'))
    if (currencyId === null) problems.push(t('ErrCurrency'))
    if (shopVat.registered && vat !== null && amount && vat >= amount) problems.push(t('ErrVat'))
    if (paidFrom === 'drawer' && !drawer.isOpen) problems.push(t('ErrDrawerClosed'))
    if (paidFrom === 'whish' && data && !data.hasWhishWallet) problems.push(t('ErrNoWhish'))
    return problems
  }

  const save = async () => {
    const problems = validate()
    setErrors(problems)
    if (problems.length > 0 || currencyId === null || !amount) return
    try {
      const saved = await create.mutateAsync({
        expenseDate: date,
        category: category.trim(),
        payee: payee.trim() || null,
        reference: reference.trim() || null,
        notes: notes.trim() || null,
        amount,
        currencyId,
        vatAmount: shopVat.registered ? (vat ?? 0) : 0,
        payeeVatNumber: shopVat.registered ? payeeVatNumber.trim() || null : null,
        paidFrom,
      })
      toast.success(t('Saved', { number: saved.number }))
      onSaved?.(saved)
      onClose()
    } catch (error) {
      setErrors([isApiError(error) ? error.message : t('common.actionFailed', { ns: 'common' })])
    }
  }

  return (
    <Modal onClose={onClose} width={620} title={t('NewExpense')}>
      <ModalBody>
        <div className={styles.form}>
          <FormError messages={errors} />
          <div className={styles.row}>
            <Field label={t('Category')} required hint={t('CategoryHint')}>
              {(a11y) => (
                <>
                  <input {...a11y} className={field.control} list={listId} maxLength={60} value={category} onChange={(e) => setCategory(e.target.value)} autoFocus />
                  <datalist id={listId}>
                    {data?.categories.map((c) => (
                      <option key={c} value={c} />
                    ))}
                  </datalist>
                </>
              )}
            </Field>
            <Field label={t('Date')} required>
              {(a11y) => <input {...a11y} type="date" className={field.control} max={today()} value={date} onChange={(e) => setDate(e.target.value)} />}
            </Field>
          </div>

          <div className={styles.row}>
            <Field label={t('Amount')} required hint={shopVat.registered ? t('AmountHintVat') : undefined}>
              {(a11y) => <NumericInput {...a11y} value={amount} onChange={setAmount} decimals={2} padDecimals min={0} prefix={currency?.notation} selectOnFocus />}
            </Field>
            <Field label={t('Currency')}>
              {(a11y) => (
                <Select<number>
                  {...a11y}
                  options={(data?.currencies ?? []).map((c) => ({ value: c.id, label: `${c.code} (${c.notation})` }))}
                  value={currency ? { value: currency.id, label: `${currency.code} (${currency.notation})` } : null}
                  onChange={(o) => o && setCurrency(o.value)}
                />
              )}
            </Field>
          </div>

          <Field label={t('PaidFrom')} hint={paidFrom === 'drawer' ? t('PaidFromDrawerHint') : paidFrom === 'whish' ? t('PaidFromWhishHint') : t('PaidFromOtherHint')}>
            {() => (
              <ChipGroup
                size="sm"
                aria-label={t('PaidFrom')}
                options={PAID_FROM.map((p) => ({ value: p, label: paidLabel(p) }))}
                value={paidFrom}
                onChange={(v) => setPaidFrom(v as ExpensePaidFrom)}
              />
            )}
          </Field>

          <div className={styles.row}>
            <Field label={t('Payee')}>
              {(a11y) => <input {...a11y} className={field.control} maxLength={100} value={payee} onChange={(e) => setPayee(e.target.value)} placeholder={t('PayeePlaceholder')} />}
            </Field>
            <Field label={t('Reference')}>
              {(a11y) => <input {...a11y} className={field.control} maxLength={100} value={reference} onChange={(e) => setReference(e.target.value)} />}
            </Field>
          </div>

          {shopVat.registered && (
            <div className={styles.row}>
              <Field label={t('VatOnBill')} hint={t('VatOnBillHint')}>
                {(a11y) => (
                  <div className={styles.inline}>
                    <NumericInput {...a11y} value={vat} onChange={setVat} decimals={2} min={0} prefix={currency?.notation} selectOnFocus />
                    <Button variant="ghost" disabled={!amount} onClick={() => setVat(vatInside(amount ?? 0, shopVat.ratePercent))}>
                      {t('VatFill', { rate: shopVat.ratePercent })}
                    </Button>
                  </div>
                )}
              </Field>
              <Field label={t('PayeeVatNumber')}>
                {(a11y) => <input {...a11y} className={field.control} dir="ltr" maxLength={50} value={payeeVatNumber} onChange={(e) => setPayeeVatNumber(e.target.value)} />}
              </Field>
            </div>
          )}

          <Field label={t('Notes')}>
            {(a11y) => <textarea {...a11y} className={field.control} rows={2} maxLength={500} value={notes} onChange={(e) => setNotes(e.target.value)} />}
          </Field>
        </div>
      </ModalBody>
      <ModalFooter>
        <Button variant="ghost" onClick={onClose} disabled={create.isPending}>
          {t('Cancel', { ns: 'common' })}
        </Button>
        <Button variant="primary" loading={create.isPending} disabled={!data} onClick={() => void save()}>
          {t('SaveExpense')}
        </Button>
      </ModalFooter>
    </Modal>
  )
}
