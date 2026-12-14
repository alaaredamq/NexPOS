import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { isApiError } from '@/api/http'
import { Button } from '@/ui/Button'
import { ChipGroup } from '@/ui/ChipGroup'
import { Field } from '@/ui/form/Field'
import field from '@/ui/form/field.module.css'
import { FormError } from '@/ui/form/FormError'
import { NumericInput } from '@/ui/form/NumericInput'
import { formatMoney } from '@/ui/format'
import { Modal, ModalBody, ModalFooter } from '@/ui/Modal'
import { Select } from '@/ui/Select'
import { toast } from '@/ui/toast'
import { useDrawerStatus } from '../../cash-drawer/useDrawerStatus'
import { useReceiptPrinting } from '../receiptActions'
import { convert, useSaveVoucher, useVoucherCurrencies, voucherPaper, VOUCHER_METHODS, type VoucherAccount, type VoucherMethod, type VoucherSaved } from './api'
import styles from './vouchers.module.css'

export interface VoucherDialogProps {
  account: VoucherAccount
  /** Shown under the title ("Mona Haddad", "Gandour"). */
  name: string
  /** What the account stands at now, in its own currency: positive = the customer owes the shop / the shop owes the supplier. */
  balance: number
  /** The account's currency: the shop's main currency for a customer, the supplier's own for a supplier. */
  accountCurrencyId?: number
  onClose: () => void
  onSaved?: (result: VoucherSaved) => void
}

/**
 * "Collect payment" (a customer pays the shop: receipt voucher RV-) and "Pay supplier" (the shop pays: payment voucher PV-), one dialog.
 * Cash goes into or out of the open drawer, in the notes it was paid in; Whish into or out of the Whish wallet; card, bank, cheque and
 * other are recorded with their reference only. Money in another currency than the account's is counted at today's rate, and the
 * dialog shows about how much before saving. After saving it offers the voucher on the receipt printer or as an A4 PDF.
 */
export function VoucherDialog({ account, name, balance, accountCurrencyId, onClose, onSaved }: VoucherDialogProps) {
  const { t } = useTranslation(['vouchers', 'common'])
  const currencies = useVoucherCurrencies()
  const drawer = useDrawerStatus()
  const save = useSaveVoucher(account)
  const printing = useReceiptPrinting()
  const collecting = account.kind === 'customers'

  const [amount, setAmount] = useState<number | null>(null)
  const [currencyChoice, setCurrency] = useState<number | null>(null)
  const [methodChoice, setMethod] = useState<VoucherMethod | null>(null)
  const [reference, setReference] = useState('')
  const [notes, setNotes] = useState('')
  const [errors, setErrors] = useState<string[]>([])
  const [saved, setSaved] = useState<VoucherSaved | null>(null)

  const list = currencies.data ?? []
  const main = list.find((c) => c.isDefault)
  const accountCurrency = list.find((c) => c.id === (accountCurrencyId ?? main?.id))
  const currency = list.find((c) => c.id === (currencyChoice ?? accountCurrency?.id))
  // Cash at the counter is the usual case while the drawer is open.
  const method: VoucherMethod = methodChoice ?? (drawer.isOpen ? 'cash' : 'other')
  const entered = amount !== null && amount > 0 ? amount : null
  const counted = entered !== null ? convert(entered, currency, accountCurrency) : null
  const otherCurrency = currency !== undefined && accountCurrency !== undefined && currency.id !== accountCurrency.id
  const after = counted !== null ? Math.round((balance - counted) * 100) / 100 : null
  const accountNotation = accountCurrency?.notation ?? ''

  const submit = async () => {
    const problems: string[] = []
    if (entered === null) problems.push(t('ErrAmount'))
    if (!currency) problems.push(t('ErrCurrency'))
    if (method === 'cash' && !drawer.isOpen) problems.push(t('ErrDrawerClosed'))
    setErrors(problems)
    if (problems.length > 0 || entered === null || !currency) return
    try {
      const result = await save.mutateAsync({ amount: entered, currencyId: currency.id, method, reference: reference.trim() || null, notes: notes.trim() || null })
      toast.success(t('Saved', { number: result.voucher.number }))
      onSaved?.(result)
      setSaved(result)
    } catch (error) {
      if (isApiError(error) && error.status === 404) {
        toast.error(error.message)
        onClose()
        return
      }
      setErrors([isApiError(error) ? error.message : t('common.actionFailed', { ns: 'common' })])
    }
  }

  const title = collecting ? t('CollectTitle') : t('PayTitle')

  if (saved) {
    const paper = voucherPaper(account, saved.voucher)
    return (
      <Modal onClose={onClose} width={460} title={title}>
        <ModalBody>
          <div className={styles.done} role="status">
            <span className={styles.doneNumber}>{saved.voucher.number}</span>
            <strong className={styles.doneAmount}>{formatMoney(saved.voucher.amount, saved.voucher.currencyNotation)}</strong>
            <span>
              <bdi>{name}</bdi> · {t(`Method_${saved.voucher.method}`)}
            </span>
            <span className={styles.muted}>
              {saved.balance === 0
                ? t('NowEven')
                : saved.balance > 0
                  ? t(collecting ? 'StillOwes' : 'StillOwed', { amount: formatMoney(saved.balance, saved.voucher.accountNotation) })
                  : t(collecting ? 'InCredit' : 'TheyOwe', { amount: formatMoney(-saved.balance, saved.voucher.accountNotation) })}
            </span>
          </div>
        </ModalBody>
        <ModalFooter>
          <Button variant="ghost" onClick={() => void printing.downloadPdf(paper.pdf, paper.fileName)}>
            {t('Pdf')}
          </Button>
          <Button loading={printing.busy} onClick={() => void printing.print(paper.print, paper.pdf, paper.fileName)}>
            {t('Print')}
          </Button>
          <Button variant="primary" onClick={onClose} autoFocus>
            {t('Done')}
          </Button>
        </ModalFooter>
      </Modal>
    )
  }

  const methodHint =
    method === 'cash'
      ? collecting
        ? t('HintCashIn')
        : t('HintCashOut')
      : method === 'whish'
        ? collecting
          ? t('HintWhishIn')
          : t('HintWhishOut')
        : t('HintRecorded')

  return (
    <Modal onClose={onClose} width={520} title={title}>
      <ModalBody>
        <div className={styles.form}>
          <p className={styles.for}>
            <bdi>{name}</bdi>
            <span className={styles.muted}>
              {balance > 0
                ? t(collecting ? 'Owes' : 'Owed', { amount: formatMoney(balance, accountNotation) })
                : balance < 0
                  ? t(collecting ? 'InCredit' : 'TheyOwe', { amount: formatMoney(-balance, accountNotation) })
                  : t('NowEven')}
            </span>
          </p>
          <FormError messages={errors} />
          <div className={styles.row}>
            <Field label={t('Amount')} required>
              {(a11y) => <NumericInput {...a11y} value={amount} onChange={setAmount} decimals={2} min={0} prefix={currency?.notation} selectOnFocus autoFocus />}
            </Field>
            <Field label={t('Currency')}>
              {(a11y) => (
                <Select<number>
                  {...a11y}
                  options={list.map((c) => ({ value: c.id, label: `${c.code} (${c.notation})` }))}
                  value={currency ? { value: currency.id, label: `${currency.code} (${currency.notation})` } : null}
                  onChange={(o) => o && setCurrency(o.value)}
                />
              )}
            </Field>
          </div>
          {balance > 0 && accountCurrency && (
            <div className={styles.quick}>
              <Button
                variant="ghost"
                onClick={() => {
                  setCurrency(accountCurrency.id)
                  setAmount(balance)
                }}
              >
                {t('PayAll', { amount: formatMoney(balance, accountNotation) })}
              </Button>
            </div>
          )}

          <Field label={collecting ? t('MethodIn') : t('MethodOut')} hint={methodHint}>
            {() => (
              <ChipGroup
                size="sm"
                aria-label={collecting ? t('MethodIn') : t('MethodOut')}
                options={VOUCHER_METHODS.map((m) => ({ value: m, label: t(`Method_${m}`) }))}
                value={method}
                onChange={(v) => setMethod(v as VoucherMethod)}
              />
            )}
          </Field>

          {entered !== null && (
            <div className={styles.effect} aria-live="polite">
              {otherCurrency && counted !== null && <span>{t('CountsAs', { amount: formatMoney(counted, accountNotation) })}</span>}
              {after !== null && (
                <strong data-direction={after < 0 ? 'credit' : 'owed'}>
                  {after === 0
                    ? t('NowEven')
                    : after > 0
                      ? t(collecting ? 'AfterOwes' : 'AfterOwed', { amount: formatMoney(after, accountNotation) })
                      : t(collecting ? 'AfterCredit' : 'AfterTheyOwe', { amount: formatMoney(-after, accountNotation) })}
                </strong>
              )}
            </div>
          )}

          <div className={styles.row}>
            <Field label={t('Reference')} hint={t('ReferenceHint')}>
              {(a11y) => <input {...a11y} className={field.control} maxLength={100} value={reference} onChange={(e) => setReference(e.target.value)} />}
            </Field>
            <Field label={t('Notes')}>
              {(a11y) => <input {...a11y} className={field.control} maxLength={500} value={notes} onChange={(e) => setNotes(e.target.value)} />}
            </Field>
          </div>
        </div>
      </ModalBody>
      <ModalFooter>
        <Button variant="ghost" onClick={onClose} disabled={save.isPending}>
          {t('Cancel', { ns: 'common' })}
        </Button>
        <Button variant="primary" loading={save.isPending} disabled={!currencies.data} onClick={() => void submit()}>
          {collecting ? t('SaveCollect') : t('SavePay')}
        </Button>
      </ModalFooter>
    </Modal>
  )
}
