import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useSearchParams } from 'react-router-dom'
import { isApiError } from '@/api/http'
import { Permissions } from '@/api/permissions'
import { useCan } from '@/core/permissions/permissions'
import { Button } from '@/ui/Button'
import { ChipGroup } from '@/ui/ChipGroup'
import { DataTable, type Column, type SortState } from '@/ui/DataTable'
import { DateRange } from '@/ui/DateRange'
import { formatDate, formatMoney, formatNumber } from '@/ui/format'
import { PageHeader } from '@/ui/PageHeader'
import { Pagination } from '@/ui/Pagination'
import { SearchBox } from '@/ui/SearchBox'
import { StatTile } from '@/ui/StatTile'
import { StatusBadge } from '@/ui/StatusBadge'
import { toast } from '@/ui/toast'
import sales from '../_shared/sales.module.css'
import { ExpenseFormModal } from './ExpenseFormModal'
import {
  downloadExpensesCsv,
  PAGE_SIZES,
  readListParams,
  useExpenseList,
  useExpenseSummary,
  writeListParams,
  type Expense,
  type ExpenseListParams,
} from './api'
import styles from './expenses.module.css'

/** `/app/expenses` - the shop's running costs, newest first, with totals per currency and per category, filters and a CSV. */
export default function ExpensesPage() {
  const { t } = useTranslation(['expenses', 'common'])
  const navigate = useNavigate()
  const canManage = useCan(Permissions.Expenses_Manage)
  const [search, setSearch] = useSearchParams()
  const params = readListParams(search)
  const list = useExpenseList(params)
  const summary = useExpenseSummary(params)
  const [adding, setAdding] = useState(false)
  const [exporting, setExporting] = useState(false)

  const update = (patch: Partial<ExpenseListParams>, resetPage = true) =>
    setSearch(writeListParams({ ...params, ...patch, page: resetPage ? 1 : (patch.page ?? params.page) }), { replace: true })

  const sort: SortState = { key: params.sort, dir: params.dir }
  const filtered = Boolean(params.q || params.status || params.category || params.from || params.to)

  const exportCsv = async () => {
    setExporting(true)
    try {
      await downloadExpensesCsv(params)
    } catch (error) {
      toast.error(error instanceof Error ? error.message : t('common.actionFailed', { ns: 'common' }))
    } finally {
      setExporting(false)
    }
  }

  const columns: Column<Expense>[] = [
    {
      key: 'number',
      header: t('Number'),
      required: true,
      mono: true,
      cell: (e) => (
        <Link className={styles.name} to={`/expenses/${e.id}`}>
          {e.number}
        </Link>
      ),
    },
    { key: 'date', header: t('Date'), sortable: true, hideBelow: 700, cell: (e) => formatDate(e.expenseDate) },
    { key: 'category', header: t('Category'), sortable: true, cell: (e) => <bdi>{e.category}</bdi> },
    {
      key: 'payee',
      header: t('Payee'),
      sortable: true,
      hideBelow: 900,
      cell: (e) => (e.payee ? <bdi>{e.payee}</bdi> : <span className={styles.muted}>-</span>),
    },
    { key: 'paidFrom', header: t('PaidFrom'), hideBelow: 1000, cell: (e) => t(`PaidFrom_${e.paidFrom}`) },
    {
      key: 'amount',
      header: t('Amount'),
      sortable: true,
      align: 'end',
      cell: (e) => <strong className="tabular-nums">{formatMoney(e.amount, e.currencyNotation)}</strong>,
    },
    {
      key: 'status',
      header: t('Status'),
      align: 'center',
      cell: (e) => <StatusBadge tone={e.status === 'cancelled' ? 'danger' : 'success'} label={e.status === 'cancelled' ? t('StatusCancelled') : t('StatusRecorded')} />,
    },
  ]

  const s = summary.data
  const totals = s ? (s.totals.length ? s.totals.map((c) => formatMoney(c.total, c.currencyNotation)).join(' · ') : formatNumber(0)) : '–'
  const top = s?.categories[0]

  return (
    <div className={sales.page}>
      <PageHeader
        title={t('Expenses')}
        count={list.data ? formatNumber(list.data.total, 0) : undefined}
        primaryActionLabel={canManage ? t('NewExpense') : undefined}
        onPrimaryAction={canManage ? () => setAdding(true) : undefined}
      >
        <Button loading={exporting} onClick={() => void exportCsv()}>
          {t('ExportCsv')}
        </Button>
      </PageHeader>

      <div className={sales.tiles}>
        <StatTile label={t('ExpensesCount')} value={s ? formatNumber(s.count, 0) : '–'} />
        <StatTile label={t('TotalSpent')} value={totals} tone="danger" />
        <StatTile label={t('LargestCategory')} value={top ? top.category : '–'} sub={top ? formatMoney(top.total, top.currencyNotation) : undefined} />
        <StatTile label={t('StatusCancelled')} value={s ? formatNumber(s.cancelledCount, 0) : '–'} />
      </div>

      {s && s.categories.length > 1 && (
        <section className={styles.card} aria-label={t('ByCategory')}>
          <h2 className={styles.cardTitle}>{t('ByCategory')}</h2>
          <ul className={styles.categories}>
            {s.categories.map((c) => (
              <li key={`${c.category}-${c.currencyNotation}`}>
                <button type="button" className={styles.categoryChip} data-active={params.category === c.category} onClick={() => update({ category: params.category === c.category ? '' : c.category })}>
                  <bdi>{c.category}</bdi>
                  <span className="tabular-nums">{formatMoney(c.total, c.currencyNotation)}</span>
                </button>
              </li>
            ))}
          </ul>
        </section>
      )}

      <DataTable<Expense>
        caption={t('Expenses')}
        columns={columns}
        rows={list.data?.items ?? []}
        rowKey={(e) => e.id}
        loading={list.isPending}
        refreshing={list.isFetching && !list.isPending}
        error={list.error ? (isApiError(list.error) ? list.error.message : t('LoadFailed')) : null}
        onRetry={() => void list.refetch()}
        emptyTitle={filtered ? t('EmptyFiltered') : t('Empty')}
        emptyMessage={filtered ? undefined : t('EmptyHint')}
        sort={sort}
        onSortChange={(next) => update(next ? { sort: next.key, dir: next.dir } : { sort: 'date', dir: 'desc' }, false)}
        onRowClick={(e) => void navigate(`/expenses/${e.id}`)}
        toolbar={
          <div className={sales.filters}>
            <div className={sales.search}>
              <SearchBox value={params.q} onSearch={(q) => update({ q })} placeholder={t('SearchPlaceholder')} aria-label={t('SearchPlaceholder')} />
            </div>
            <div className={sales.chips}>
              <span className={sales.chipsLabel}>{t('Status')}</span>
              <ChipGroup
                size="sm"
                aria-label={t('Status')}
                options={[
                  { value: '', label: t('AllStatuses') },
                  { value: 'recorded', label: t('StatusRecorded') },
                  { value: 'cancelled', label: t('StatusCancelled') },
                ]}
                value={params.status}
                onChange={(status) => update({ status: status === 'recorded' || status === 'cancelled' ? status : '' })}
              />
            </div>
            <DateRange value={{ from: params.from, to: params.to }} onChange={({ from, to }) => update({ from, to })} />
            {params.category && (
              <span className={styles.filterChip}>
                <bdi>{params.category}</bdi>
                <button type="button" className={styles.chipClear} aria-label={t('ClearCategory')} onClick={() => update({ category: '' })}>
                  ×
                </button>
              </span>
            )}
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

      {adding && <ExpenseFormModal onClose={() => setAdding(false)} />}
    </div>
  )
}
