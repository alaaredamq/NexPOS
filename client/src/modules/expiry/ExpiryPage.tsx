import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { isApiError } from '@/api/http'
import { Permissions } from '@/api/permissions'
import { useCan } from '@/core/permissions/permissions'
import { Button } from '@/ui/Button'
import { DataTable, type Column } from '@/ui/DataTable'
import { formatDate, formatQty } from '@/ui/format'
import { NumericInput } from '@/ui/form/NumericInput'
import { PageHeader } from '@/ui/PageHeader'
import { SearchBox } from '@/ui/SearchBox'
import { Skeleton } from '@/ui/Skeleton'
import { StatTile } from '@/ui/StatTile'
import { StatusBadge } from '@/ui/StatusBadge'
import { toast } from '@/ui/toast'
import { saveDownload } from '../_shared/saveDownload'
import { expiryApi, useExpiryOverview, useSetAlertDays, type ExpiryBatch } from './api'
import styles from './expiry.module.css'

type Range = 'due' | '90' | 'all'

/** "In 3 days", "Today", "2 days ago". */
export function useDaysLeftText() {
  const { t } = useTranslation('expiry')
  return (days: number) => (days === 0 ? t('Today') : days > 0 ? t('InDays', { count: days }) : t('DaysAgo', { count: -days }))
}

export const statusTone = (status: string): 'danger' | 'warning' | 'success' => (status === 'expired' ? 'danger' : status === 'soon' ? 'warning' : 'success')

/**
 * `/app/expiry`: every product's stock by the day it expires, earliest first - "20 until 10 March, 30 until 2 May" are two rows - with what
 * has expired and what expires within the alert period, and the alert period itself. Each batch inside it gets its own alert.
 */
export default function ExpiryPage() {
  const { t } = useTranslation(['expiry', 'common'])
  const [range, setRange] = useState<Range>('due')
  const [q, setQ] = useState('')
  const firstLoad = useExpiryOverview(null, '')
  const alertDays = firstLoad.data?.alertDays ?? null
  const withinDays = range === 'all' ? null : range === '90' ? 90 : alertDays ?? 30
  const overview = useExpiryOverview(withinDays, q)
  const daysLeft = useDaysLeftText()
  const [exporting, setExporting] = useState(false)

  const download = async () => {
    setExporting(true)
    try {
      saveDownload(await expiryApi.csv(withinDays, q), 'expiry.csv')
    } catch (e) {
      toast.error(isApiError(e) ? e.message : t('ExportFailed'))
    } finally {
      setExporting(false)
    }
  }

  const columns: Column<ExpiryBatch>[] = [
    {
      key: 'product',
      header: t('Product'),
      required: true,
      cell: (b) => (
        <Link to={`/products/${b.productId}`} className={styles.name}>
          <bdi>{b.productName}</bdi>
        </Link>
      ),
    },
    { key: 'barcode', header: t('Barcode'), hideBelow: 800, cell: (b) => (b.barcode ? <bdi dir="ltr">{b.barcode}</bdi> : '') },
    { key: 'date', header: t('ExpiryDate'), required: true, cell: (b) => formatDate(b.expiryDate) },
    {
      key: 'left',
      header: t('DaysLeft'),
      cell: (b) => <StatusBadge tone={statusTone(b.status)} label={daysLeft(b.daysLeft)} />,
    },
    {
      key: 'qty',
      header: t('QuantityLeft'),
      align: 'end',
      required: true,
      cell: (b) => (
        <span>
          <strong>{formatQty(b.quantity)}</strong>
          {b.initialQuantity !== b.quantity && <span className={styles.muted}> / {formatQty(b.initialQuantity)}</span>}
          {b.unit && b.unit !== 'piece' ? ` ${b.unit}` : ''}
        </span>
      ),
    },
  ]

  return (
    <div className={styles.page}>
      <PageHeader title={t('Title')}>
        <Button loading={exporting} disabled={exporting || !overview.data} onClick={() => void download()}>
          {t('ExportCsv')}
        </Button>
      </PageHeader>
      <p className={styles.intro}>{t('Intro')}</p>

      {/* Keyed by the saved value: a new value from the server starts the field over. */}
      {alertDays !== null && <AlertPeriod key={alertDays} days={alertDays} />}

      <section className={styles.card} aria-label={t('Show')}>
        <div className={styles.row}>
          <div className={styles.chips} role="radiogroup" aria-label={t('Show')}>
            {(['due', '90', 'all'] as const).map((r) => (
              <Button key={r} variant={range === r ? 'primary' : 'ghost'} role="radio" aria-checked={range === r} onClick={() => setRange(r)}>
                {r === 'due' ? t('ShowDue', { count: alertDays ?? 30 }) : r === '90' ? t('Show90') : t('ShowAll')}
              </Button>
            ))}
          </div>
          <SearchBox value={q} onSearch={setQ} placeholder={t('Search')} aria-label={t('Search')} />
        </div>
      </section>

      {overview.isPending ? (
        <Skeleton height={280} />
      ) : overview.isError && !overview.data ? (
        <div role="alert" className={styles.error}>
          <span>{overview.error.message}</span>
          <Button onClick={() => void overview.refetch()}>{t('common.retry', { ns: 'common' })}</Button>
        </div>
      ) : overview.data ? (
        <>
          <div className={styles.tiles}>
            <StatTile label={t('Expired')} value={String(overview.data.expiredBatches)} tone={overview.data.expiredBatches > 0 ? 'danger' : 'default'} />
            <StatTile label={t('ExpiringSoon', { count: overview.data.alertDays })} value={String(overview.data.soonBatches)} />
          </div>
          <section className={styles.card}>
            <DataTable<ExpiryBatch>
              caption={t('Title')}
              columns={columns}
              rows={overview.data.batches}
              rowKey={(b) => b.id}
              emptyTitle={range === 'all' ? t('NoneAtAll') : t('NoneDue')}
            />
          </section>
        </>
      ) : null}
    </div>
  )
}

/** "Alert me N days before": the shop-wide alert period (changing it re-checks the alerts at once). */
function AlertPeriod({ days }: { days: number }) {
  const { t } = useTranslation('expiry')
  const canEdit = useCan(Permissions.Settings_Edit)
  const save = useSetAlertDays()
  const [value, setValue] = useState<number | null>(days)

  if (!canEdit) return <p className={styles.muted}>{t('AlertPeriodReadOnly', { count: days })}</p>

  const valid = value !== null && value >= 0 && value <= 365
  return (
    <section className={styles.card} aria-labelledby="alert-period">
      <h2 className={styles.cardTitle} id="alert-period">
        {t('AlertPeriod')}
      </h2>
      <div className={styles.row}>
        <label className={styles.inline}>
          <span>{t('AlertMe')}</span>
          <span className={styles.days}>
            <NumericInput value={value} onChange={setValue} decimals={0} min={0} max={365} aria-label={t('AlertDays')} />
          </span>
          <span>{t('DaysBefore')}</span>
        </label>
        <Button
          variant="primary"
          disabled={!valid || value === days}
          loading={save.isPending}
          onClick={() =>
            void save
              .mutateAsync(value!)
              .then(() => toast.success(t('AlertPeriodSaved')))
              .catch((e: unknown) => toast.error(isApiError(e) ? e.message : t('SaveFailed')))
          }
        >
          {t('Save')}
        </Button>
      </div>
      <p className={styles.muted}>{t('AlertPeriodHint')}</p>
    </section>
  )
}
