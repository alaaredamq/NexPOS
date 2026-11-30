import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useParams } from 'react-router-dom'
import { isApiError } from '@/api/http'
import { Permissions } from '@/api/permissions'
import { useCan } from '@/core/permissions/permissions'
import { NotFoundPage } from '@/shell/pages/pages'
import { Button } from '@/ui/Button'
import { Field } from '@/ui/form/Field'
import field from '@/ui/form/field.module.css'
import { FormError } from '@/ui/form/FormError'
import { formatDate, formatDateTime, formatMoney } from '@/ui/format'
import { Loader } from '@/ui/Loader'
import { Modal, ModalBody, ModalFooter } from '@/ui/Modal'
import { PageHeader } from '@/ui/PageHeader'
import { StatusBadge } from '@/ui/StatusBadge'
import { toast } from '@/ui/toast'
import { useCancelExpense, useExpense, type Expense } from './api'
import styles from './expenses.module.css'

/** `/app/expenses/:id` - one expense, and cancelling it when it was entered by mistake. */
export default function ExpenseDetailsPage() {
  const { t } = useTranslation(['expenses', 'common'])
  const id = Number(useParams().id)
  const query = useExpense(id)
  const canManage = useCan(Permissions.Expenses_Manage)
  const [cancelling, setCancelling] = useState(false)

  if (query.isPending) return <Loader fullSection size="lg" />
  if (query.error) return isApiError(query.error) && query.error.status === 404 ? <NotFoundPage /> : <p role="alert">{query.error.message}</p>

  const e = query.data
  const cancelled = e.status === 'cancelled'
  const money = (v: number) => formatMoney(v, e.currencyNotation)
  const none = <span className={styles.muted}>-</span>

  return (
    <div className={styles.page}>
      <PageHeader title={e.number} back={{ to: '/expenses', label: t('BackToExpenses') }}>
        <StatusBadge filled tone={cancelled ? 'danger' : 'success'} label={cancelled ? t('StatusCancelled') : t('StatusRecorded')} />
        {canManage && !cancelled && (
          <Button variant="danger" onClick={() => setCancelling(true)}>
            {t('CancelExpense')}
          </Button>
        )}
      </PageHeader>

      {cancelled && (
        <div className={styles.cancelBanner} role="status">
          <strong>{t('CancelledBanner', { date: e.cancelledAt ? formatDateTime(e.cancelledAt) : '', by: e.cancelledBy ?? '-' })}</strong>
          {e.cancelReason && <bdi>{e.cancelReason}</bdi>}
        </div>
      )}

      <section className={styles.card}>
        <dl className={styles.facts}>
          <div>
            <dt>{t('Category')}</dt>
            <dd>
              <bdi>{e.category}</bdi>
            </dd>
          </div>
          <div>
            <dt>{t('Date')}</dt>
            <dd>{formatDate(e.expenseDate)}</dd>
          </div>
          <div>
            <dt>{t('Amount')}</dt>
            <dd>
              <strong className="tabular-nums">{money(e.amount)}</strong>
            </dd>
          </div>
          {e.vatAmount > 0 && (
            <div>
              <dt>{t('VatIncluded')}</dt>
              <dd className="tabular-nums">{money(e.vatAmount)}</dd>
            </div>
          )}
          <div>
            <dt>{t('PaidFrom')}</dt>
            <dd>{t(`PaidFrom_${e.paidFrom}`)}</dd>
          </div>
          <div>
            <dt>{t('Payee')}</dt>
            <dd>{e.payee ? <bdi>{e.payee}</bdi> : none}</dd>
          </div>
          <div>
            <dt>{t('Reference')}</dt>
            <dd>{e.reference ? <bdi>{e.reference}</bdi> : none}</dd>
          </div>
          {e.payeeVatNumber && (
            <div>
              <dt>{t('PayeeVatNumber')}</dt>
              <dd dir="ltr">{e.payeeVatNumber}</dd>
            </div>
          )}
          <div>
            <dt>{t('EnteredBy')}</dt>
            <dd>{e.createdBy ? <bdi>{e.createdBy}</bdi> : none}</dd>
          </div>
          {e.notes && (
            <div className={styles.factWide}>
              <dt>{t('Notes')}</dt>
              <dd>
                <bdi>{e.notes}</bdi>
              </dd>
            </div>
          )}
        </dl>
      </section>

      {cancelling && <CancelDialog expense={e} onClose={() => setCancelling(false)} />}
    </div>
  )
}

/** Cancelling keeps the money movement: the cash drop or the wallet row stays (the money did leave), as the dialog says. */
function CancelDialog({ expense, onClose }: { expense: Expense; onClose: () => void }) {
  const { t } = useTranslation(['expenses', 'common'])
  const cancel = useCancelExpense()
  const [reason, setReason] = useState('')
  const [errors, setErrors] = useState<string[]>([])

  const submit = async () => {
    setErrors([])
    try {
      await cancel.mutateAsync({ id: expense.id, reason: reason.trim() || null })
      toast.success(t('Cancelled', { number: expense.number }))
      onClose()
    } catch (error) {
      setErrors([isApiError(error) ? error.message : t('common.actionFailed', { ns: 'common' })])
    }
  }

  return (
    <Modal onClose={onClose} width={520} title={t('CancelTitle', { number: expense.number })}>
      <ModalBody>
        <div className={styles.form}>
          <FormError messages={errors} />
          <p>{t('CancelExplain', { amount: formatMoney(expense.amount, expense.currencyNotation) })}</p>
          {(expense.paidFrom === 'drawer' || expense.paidFrom === 'whish') && <p className={styles.hint}>{t(`CancelMoneyStays_${expense.paidFrom}`)}</p>}
          <Field label={t('CancelReason')}>
            {(a11y) => <textarea {...a11y} className={field.control} rows={2} maxLength={500} value={reason} onChange={(ev) => setReason(ev.target.value)} autoFocus />}
          </Field>
        </div>
      </ModalBody>
      <ModalFooter>
        <Button variant="ghost" onClick={onClose} disabled={cancel.isPending}>
          {t('KeepExpense')}
        </Button>
        <Button variant="danger" loading={cancel.isPending} onClick={() => void submit()}>
          {t('ConfirmCancel')}
        </Button>
      </ModalFooter>
    </Modal>
  )
}
