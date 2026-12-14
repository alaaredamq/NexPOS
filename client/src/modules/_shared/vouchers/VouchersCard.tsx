import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { isApiError } from '@/api/http'
import { Button } from '@/ui/Button'
import { DataTable, type Column } from '@/ui/DataTable'
import { Field } from '@/ui/form/Field'
import field from '@/ui/form/field.module.css'
import { FormError } from '@/ui/form/FormError'
import { formatDateTime, formatMoney } from '@/ui/format'
import { IconButton } from '@/ui/IconButton'
import { Modal, ModalBody, ModalFooter } from '@/ui/Modal'
import { Pagination } from '@/ui/Pagination'
import { StatusBadge } from '@/ui/StatusBadge'
import { toast } from '@/ui/toast'
import { useReceiptPrinting } from '../receiptActions'
import { useCancelVoucher, useVouchers, voucherPaper, VOUCHER_PAGE_SIZE, type Voucher, type VoucherAccount } from './api'
import styles from './vouchers.module.css'

interface Props {
  account: VoucherAccount
  /** May take a payment back (`Customers.AdjustDebt` / `Suppliers.AdjustDebt`). */
  canCancel: boolean
  /** Class of the card around the table, so it sits like the page's other cards. */
  className?: string
  titleClassName?: string
}

/**
 * The account's receipt or payment vouchers, newest first: number, date, how it was paid, the amount (and what it counted as when paid
 * in another currency), and reprint, PDF and cancel. A cancelled voucher stays in the list, struck through, with its reason.
 */
export function VouchersCard({ account, canCancel, className, titleClassName }: Props) {
  const { t } = useTranslation(['vouchers', 'common'])
  const [page, setPage] = useState(1)
  const list = useVouchers(account, page)
  const printing = useReceiptPrinting()
  const [cancelling, setCancelling] = useState<Voucher | null>(null)
  const collecting = account.kind === 'customers'

  const columns: Column<Voucher>[] = [
    {
      key: 'number',
      header: t('Number'),
      required: true,
      cell: (v) => (
        <span className={styles.number} data-cancelled={v.isCancelled}>
          {v.number}
        </span>
      ),
    },
    { key: 'date', header: t('Date', { ns: 'common' }), hideBelow: 700, cell: (v) => formatDateTime(v.date) },
    {
      key: 'method',
      header: t('Method'),
      cell: (v) =>
        v.isCancelled ? (
          <span title={v.cancelReason ?? undefined}>
            <StatusBadge tone="danger" label={t('Cancelled')} />
          </span>
        ) : (
          <span>
            {t(`Method_${v.method}`)}
            {v.reference && (
              <span className={styles.muted}>
                {' · '}
                <bdi>{v.reference}</bdi>
              </span>
            )}
          </span>
        ),
    },
    { key: 'by', header: t('MadeBy'), hideBelow: 1000, cell: (v) => <bdi>{v.madeBy}</bdi> },
    {
      key: 'amount',
      header: t('Amount'),
      align: 'end',
      cell: (v) => (
        <span className={styles.amount} data-cancelled={v.isCancelled}>
          {formatMoney(v.amount, v.currencyNotation)}
          {v.currencyNotation !== v.accountNotation && <small>{formatMoney(v.accountAmount, v.accountNotation)}</small>}
        </span>
      ),
    },
    {
      key: 'actions',
      header: '',
      align: 'end',
      cell: (v) => {
        const paper = voucherPaper(account, v)
        return (
          <span className={styles.actions}>
            <IconButton icon="print" size="sm" label={t('PrintOf', { number: v.number })} disabled={printing.busy} onClick={() => void printing.print(paper.print, paper.pdf, paper.fileName)} />
            <IconButton icon="download" size="sm" label={t('PdfOf', { number: v.number })} onClick={() => void printing.downloadPdf(paper.pdf, paper.fileName)} />
            {canCancel && !v.isCancelled && <IconButton icon="close" size="sm" tone="danger" label={t('CancelOf', { number: v.number })} onClick={() => setCancelling(v)} />}
          </span>
        )
      },
    },
  ]

  return (
    <section className={className} aria-labelledby={`vouchers-${account.kind}`}>
      <h2 className={titleClassName} id={`vouchers-${account.kind}`}>
        {collecting ? t('ReceiptsTitle') : t('PaymentsTitle')}
      </h2>
      <DataTable<Voucher>
        caption={collecting ? t('ReceiptsTitle') : t('PaymentsTitle')}
        columns={columns}
        rows={list.data?.items ?? []}
        rowKey={(v) => v.id}
        loading={list.isPending}
        refreshing={list.isFetching && !list.isPending}
        error={list.isError ? list.error.message : null}
        onRetry={() => void list.refetch()}
        emptyTitle={collecting ? t('NoReceipts') : t('NoPayments')}
        footer={
          (list.data?.total ?? 0) > VOUCHER_PAGE_SIZE ? (
            <Pagination page={page} pageSize={VOUCHER_PAGE_SIZE} total={list.data?.total ?? 0} pageSizes={[VOUCHER_PAGE_SIZE]} onPageChange={setPage} />
          ) : null
        }
      />
      {cancelling && <CancelVoucherDialog account={account} voucher={cancelling} onClose={() => setCancelling(null)} />}
    </section>
  )
}

/** Takes a voucher back: the money goes back out of (or into) the drawer or wallet and the balance returns. A reason is required. */
function CancelVoucherDialog({ account, voucher, onClose }: { account: VoucherAccount; voucher: Voucher; onClose: () => void }) {
  const { t } = useTranslation(['vouchers', 'common'])
  const cancel = useCancelVoucher(account)
  const [reason, setReason] = useState('')
  const [errors, setErrors] = useState<string[]>([])

  const submit = async () => {
    if (reason.trim().length < 3) {
      setErrors([t('ErrReason')])
      return
    }
    try {
      await cancel.mutateAsync({ id: voucher.id, reason: reason.trim() })
      toast.success(t('CancelledToast', { number: voucher.number }))
      onClose()
    } catch (error) {
      setErrors([isApiError(error) ? error.message : t('common.actionFailed', { ns: 'common' })])
    }
  }

  return (
    <Modal onClose={onClose} width={460} title={t('CancelTitle', { number: voucher.number })}>
      <ModalBody>
        <div className={styles.form}>
          <p className={styles.for}>
            <bdi>{voucher.accountName}</bdi>
            <span>{formatMoney(voucher.amount, voucher.currencyNotation)}</span>
          </p>
          <p className={styles.muted}>{voucher.method === 'cash' ? t('CancelCashHint') : voucher.method === 'whish' ? t('CancelWhishHint') : t('CancelHint')}</p>
          <FormError messages={errors} />
          <Field label={t('Reason')} required>
            {(a11y) => <textarea {...a11y} className={field.control} rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} autoFocus />}
          </Field>
        </div>
      </ModalBody>
      <ModalFooter>
        <Button variant="ghost" onClick={onClose} disabled={cancel.isPending}>
          {t('Back')}
        </Button>
        <Button variant="danger" loading={cancel.isPending} onClick={() => void submit()}>
          {t('CancelVoucher')}
        </Button>
      </ModalFooter>
    </Modal>
  )
}
