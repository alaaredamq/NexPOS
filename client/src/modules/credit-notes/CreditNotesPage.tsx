import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { isApiError } from '@/api/http'
import { DataTable, type Column } from '@/ui/DataTable'
import { DateRange } from '@/ui/DateRange'
import { formatDateTime, formatMoney, formatNumber } from '@/ui/format'
import { IconButton } from '@/ui/IconButton'
import { PageHeader } from '@/ui/PageHeader'
import { Pagination } from '@/ui/Pagination'
import { SearchBox } from '@/ui/SearchBox'
import { useReceiptPrinting } from '../_shared/receiptActions'
import sales from '../_shared/sales.module.css'
import { creditNotePaper, PAGE_SIZES, readListParams, useCreditNoteList, writeListParams, type CreditNote, type CreditNoteListParams } from './api'
import styles from './creditNotes.module.css'

/** `/app/credit-notes` - returns against sales, newest first. A return is made from its receipt (Receipts > a receipt > Return items). */
export default function CreditNotesPage() {
  const { t } = useTranslation(['creditNotes', 'common'])
  const navigate = useNavigate()
  const printing = useReceiptPrinting()
  const [search, setSearch] = useSearchParams()
  const params = readListParams(search)
  const list = useCreditNoteList(params)

  const update = (patch: Partial<CreditNoteListParams>, resetPage = true) =>
    setSearch(writeListParams({ ...params, ...patch, page: resetPage ? 1 : (patch.page ?? params.page) }), { replace: true })
  const filtered = Boolean(params.q || params.from || params.to)

  const columns: Column<CreditNote>[] = [
    {
      key: 'number',
      header: t('Number'),
      required: true,
      mono: true,
      cell: (n) => (
        <Link className={styles.name} to={`/credit-notes/${n.id}`}>
          {n.number}
        </Link>
      ),
    },
    { key: 'date', header: t('Date'), hideBelow: 700, cell: (n) => formatDateTime(n.date) },
    {
      key: 'receipt',
      header: t('Receipt'),
      mono: true,
      cell: (n) => (
        <Link className={styles.name} to={`/receipts/${n.receiptId}`} onClick={(e) => e.stopPropagation()}>
          {n.receiptNumber}
        </Link>
      ),
    },
    {
      key: 'customer',
      header: t('Customer'),
      hideBelow: 900,
      cell: (n) => (n.customerName ? <bdi>{n.customerName}</bdi> : <span className={styles.muted}>{t('WalkIn')}</span>),
    },
    { key: 'method', header: t('RefundMethod'), hideBelow: 1000, cell: (n) => t(`Method_${n.refundMethod}`) },
    {
      key: 'total',
      header: t('Refund'),
      align: 'end',
      cell: (n) => <strong className="tabular-nums">{formatMoney(n.total, n.currencyNotation)}</strong>,
    },
  ]

  return (
    <div className={sales.page}>
      <PageHeader title={t('Returns')} count={list.data ? formatNumber(list.data.total, 0) : undefined} />
      <p className={sales.help}>{t('ListExplain')}</p>

      <DataTable<CreditNote>
        caption={t('Returns')}
        columns={columns}
        rows={list.data?.items ?? []}
        rowKey={(n) => n.id}
        loading={list.isPending}
        refreshing={list.isFetching && !list.isPending}
        error={list.error ? (isApiError(list.error) ? list.error.message : t('LoadFailed')) : null}
        onRetry={() => void list.refetch()}
        emptyTitle={filtered ? t('EmptyFiltered') : t('Empty')}
        emptyMessage={filtered ? undefined : t('EmptyHint')}
        onRowClick={(n) => void navigate(`/credit-notes/${n.id}`)}
        rowActions={(n) => {
          const paper = creditNotePaper(n)
          return <IconButton icon="print" label={t('PrintOf', { number: n.number })} disabled={printing.busy} onClick={() => void printing.print(paper.print, paper.pdf, paper.fileName)} />
        }}
        toolbar={
          <div className={sales.filters}>
            <div className={sales.search}>
              <SearchBox value={params.q} onSearch={(q) => update({ q })} placeholder={t('SearchPlaceholder')} aria-label={t('SearchPlaceholder')} />
            </div>
            <DateRange value={{ from: params.from, to: params.to }} onChange={({ from, to }) => update({ from, to })} />
          </div>
        }
        footer={
          <Pagination
            page={params.page}
            pageSize={params.pageSize}
            total={list.data?.total ?? 0}
            pageSizes={PAGE_SIZES}
            onPageChange={(page) => update({ page }, false)}
            onPageSizeChange={(pageSize) => update({ pageSize })}
          />
        }
      />
    </div>
  )
}
