import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { isApiError } from '@/api/http'
import { Button } from '@/ui/Button'
import { DataTable, type Column } from '@/ui/DataTable'
import { DateRange } from '@/ui/DateRange'
import { formatMoney, formatNumber, toDateInputValue } from '@/ui/format'
import { PageHeader } from '@/ui/PageHeader'
import { Skeleton } from '@/ui/Skeleton'
import { StatTile } from '@/ui/StatTile'
import { toast } from '@/ui/toast'
import { saveDownload } from '../_shared/saveDownload'
import { profitLossApi, useProfitLoss, type ProfitLoss, type ProfitLossMonth, type Range } from './api'
import { monthRange, quarterRange, useRangeParam } from './range'
import styles from './reports.module.css'

const thisMonth = () => monthRange(0)

function thisYear(today = new Date()): Range {
  return { from: toDateInputValue(new Date(today.getFullYear(), 0, 1)), to: toDateInputValue(new Date(today.getFullYear(), 11, 31)) }
}

/** `Nov 2026` from `2026-11`. */
function monthName(month: string): string {
  const [y, m] = month.split('-').map(Number)
  const lang = document.documentElement.lang || 'en'
  return new Intl.DateTimeFormat(`${lang}-u-nu-latn`, { month: 'short', year: 'numeric' }).format(new Date(y ?? 1970, (m ?? 1) - 1, 1))
}

/**
 * `/app/reports/profit-loss`: what the shop earned in a period - sales less their VAT, less what the goods sold cost, less the
 * expenses - in the main currency, with a month by month table and a CSV. Every plan, any period.
 */
export default function ProfitLossPage() {
  const { t } = useTranslation(['reports', 'common'])
  const [range, setRange] = useRangeParam(thisMonth)
  const report = useProfitLoss(range)
  const [exporting, setExporting] = useState(false)

  const download = async () => {
    setExporting(true)
    try {
      saveDownload(await profitLossApi.csv(range), `profit-loss_${range.from}_${range.to}.csv`)
    } catch (e) {
      toast.error(isApiError(e) ? e.message : t('ExportFailed'))
    } finally {
      setExporting(false)
    }
  }

  const picks: { label: string; range: Range }[] = [
    { label: t('Vat_ThisMonth'), range: monthRange(0) },
    { label: t('Vat_LastMonth'), range: monthRange(-1) },
    { label: t('Vat_ThisQuarter'), range: quarterRange(0) },
    { label: t('Pl_ThisYear'), range: thisYear() },
  ]

  return (
    <div className={styles.page}>
      <PageHeader title={t('Pl_Title')}>
        <Button loading={exporting} disabled={exporting || !report.data} onClick={() => void download()}>
          {t('ExportCsv')}
        </Button>
      </PageHeader>
      <p className={styles.intro}>{t('Pl_Description')}</p>

      <section className={styles.filters} aria-label={t('Vat_Period')}>
        <h2 className={styles.cardTitle}>{t('Vat_Period')}</h2>
        <div className={styles.filterRow}>
          {picks.map((p) => (
            <Button key={p.label} variant={p.range.from === range.from && p.range.to === range.to ? 'primary' : 'ghost'} onClick={() => setRange(p.range)}>
              {p.label}
            </Button>
          ))}
        </div>
        <div className={styles.filterRow}>
          <DateRange value={range} onChange={setRange} presets={false} />
        </div>
      </section>

      {report.isPending ? (
        <Skeleton height={360} />
      ) : report.isError && !report.data ? (
        <div className={styles.error} role="alert">
          <span>{report.error.message}</span>
          <Button onClick={() => void report.refetch()}>{t('common.retry', { ns: 'common' })}</Button>
        </div>
      ) : report.data ? (
        <Statement report={report.data} />
      ) : null}
    </div>
  )
}

function Statement({ report: p }: { report: ProfitLoss }) {
  const { t } = useTranslation(['reports', 'common'])
  const money = (v: number) => formatMoney(v, p.currencyNotation)
  const minus = (v: number) => formatMoney(-v, p.currencyNotation)
  const tone = (v: number) => (v < 0 ? 'danger' : v > 0 ? 'success' : 'default')

  const monthColumns: Column<ProfitLossMonth>[] = [
    { key: 'month', header: t('Pl_Month'), required: true, cell: (m) => <strong>{monthName(m.month)}</strong> },
    { key: 'sales', header: t('Pl_NetSales'), align: 'end', cell: (m) => money(m.netSales) },
    { key: 'cost', header: t('Pl_CostOfGoods'), align: 'end', hideBelow: 700, cell: (m) => money(m.costOfGoods) },
    { key: 'expenses', header: t('Pl_Expenses'), align: 'end', hideBelow: 700, cell: (m) => money(m.expenses) },
    {
      key: 'profit',
      header: t('Pl_NetProfit'),
      align: 'end',
      required: true,
      cell: (m) => (
        <strong className={styles.plAmount} data-tone={tone(m.netProfit)}>
          {money(m.netProfit)}
        </strong>
      ),
    },
  ]

  return (
    <div className={styles.results}>
      <div className={styles.tiles}>
        <StatTile label={t('Pl_NetSales')} value={money(p.netSales)} sub={t('Pl_SalesCount', { count: formatNumber(p.salesCount, 0) })} />
        <StatTile label={t('Pl_GrossProfit')} value={money(p.grossProfit)} sub={t('Pl_Margin', { value: formatNumber(p.grossMarginPercent, 1) })} />
        <StatTile label={t('Pl_Expenses')} value={money(p.expenses)} />
        <StatTile label={p.netProfit < 0 ? t('Pl_NetLoss') : t('Pl_NetProfit')} value={money(Math.abs(p.netProfit))} tone={tone(p.netProfit)} />
      </div>

      <section className={styles.card} aria-label={t('Pl_Statement')}>
        <h2 className={styles.cardTitle}>{t('Pl_Statement')}</h2>
        <dl className={styles.statement}>
          <div>
            <dt>{t('Pl_SalesInclVat')}</dt>
            <dd>{money(p.salesInclVat)}</dd>
          </div>
          {p.returns > 0 && (
            <div data-kind="less">
              <dt>{t('Pl_Returns')}</dt>
              <dd>{minus(p.returns)}</dd>
            </div>
          )}
          {p.vat > 0 && (
            <div data-kind="less">
              <dt>{t('Pl_Vat')}</dt>
              <dd>{minus(p.vat)}</dd>
            </div>
          )}
          <div data-kind="subtotal">
            <dt>{t('Pl_NetSales')}</dt>
            <dd>{money(p.netSales)}</dd>
          </div>
          <div data-kind="less">
            <dt>{t('Pl_CostOfGoods')}</dt>
            <dd>{minus(p.costOfGoods)}</dd>
          </div>
          <div data-kind="subtotal">
            <dt>{t('Pl_GrossProfit')}</dt>
            <dd>{money(p.grossProfit)}</dd>
          </div>
          {p.expensesByCategory.map((c) => (
            <div key={c.category} data-kind="less">
              <dt>
                <bdi>{c.category}</bdi>
              </dt>
              <dd>{minus(c.amount)}</dd>
            </div>
          ))}
          {p.expensesByCategory.length === 0 && (
            <div data-kind="less">
              <dt>{t('Pl_Expenses')}</dt>
              <dd>{minus(0)}</dd>
            </div>
          )}
          <div data-kind="total">
            <dt>{p.netProfit < 0 ? t('Pl_NetLoss') : t('Pl_NetProfit')}</dt>
            <dd className={styles.plAmount} data-tone={tone(p.netProfit)}>
              {money(p.netProfit)}
            </dd>
          </div>
        </dl>
        <ul className={styles.plNotes}>
          <li>{t('Pl_NoteCurrency', { currency: p.currencyCode })}</li>
          <li>{t('Pl_NotePurchases')}</li>
          {p.discounts > 0 && <li>{t('Pl_NoteDiscounts', { amount: money(p.discounts) })}</li>}
          {p.estimatedCostLines > 0 && <li>{t('Pl_NoteEstimated', { count: p.estimatedCostLines })}</li>}
          {p.missingCostLines > 0 && <li data-tone="warn">{t('Pl_NoteMissing', { count: p.missingCostLines })}</li>}
        </ul>
      </section>

      {p.months.length > 1 && (
        <section className={styles.card}>
          <h2 className={styles.cardTitle}>{t('Pl_ByMonth')}</h2>
          <DataTable<ProfitLossMonth> caption={t('Pl_ByMonth')} columns={monthColumns} rows={[...p.months]} rowKey={(m) => m.month} />
        </section>
      )}
    </div>
  )
}
