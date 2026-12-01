import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { isApiError } from '@/api/http'
import { Button } from '@/ui/Button'
import { DataTable, type Column } from '@/ui/DataTable'
import { DateRange } from '@/ui/DateRange'
import { formatMoney, formatNumber } from '@/ui/format'
import { PageHeader } from '@/ui/PageHeader'
import { Skeleton } from '@/ui/Skeleton'
import { StatTile } from '@/ui/StatTile'
import { toast } from '@/ui/toast'
import { saveDownload } from '../_shared/saveDownload'
import { useVatReport, vatReportApi, type Range, type VatReport, type VatReportCurrency } from './api'
import { monthRange, quarterRange, useRangeParam } from './range'
import styles from './reports.module.css'

const lastMonth = () => monthRange(-1)

/** `12,345,678 LBP` - VAT returns are stated in Lebanese pounds. */
const lbp = (amount: number) => `${formatNumber(amount, 0)} LBP`

/**
 * `/app/reports/vat`: the VAT return of a period - VAT collected on sales (output) minus VAT paid on purchases (input), in LBP at each
 * document's own day's rate, with the sales and purchases split into standard / zero-rated / exempt per currency, and a CSV for the
 * accountant. Every plan, any period: VAT is owed whatever the plan.
 */
export default function VatReportPage() {
  const { t } = useTranslation(['reports', 'common'])
  const [range, setRange] = useRangeParam(lastMonth)
  const report = useVatReport(range)
  const [exporting, setExporting] = useState(false)

  const download = async () => {
    setExporting(true)
    try {
      saveDownload(await vatReportApi.csv(range), `vat-return_${range.from}_${range.to}.csv`)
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
    { label: t('Vat_LastQuarter'), range: quarterRange(-1) },
  ]

  return (
    <div className={styles.page}>
      <PageHeader title={t('Vat_Title')}>
        <Button loading={exporting} disabled={exporting || !report.data} onClick={() => void download()}>
          {t('Vat_ExportCsv')}
        </Button>
      </PageHeader>
      <p className={styles.intro}>{t('Vat_Description')}</p>

      <section className={styles.filters} aria-label={t('Vat_Period')}>
        <h2 className={styles.cardTitle}>{t('Vat_Period')}</h2>
        <div className={styles.filterRow}>
          {picks.map((p) => (
            <Button
              key={p.label}
              variant={p.range.from === range.from && p.range.to === range.to ? 'primary' : 'ghost'}
              onClick={() => setRange(p.range)}
            >
              {p.label}
            </Button>
          ))}
        </div>
        <div className={styles.filterRow}>
          <DateRange value={range} onChange={setRange} presets={false} />
        </div>
      </section>

      {report.isPending ? (
        <Skeleton height={320} />
      ) : report.isError && !report.data ? (
        <div className={styles.error} role="alert">
          <span>{report.error.message}</span>
          <Button onClick={() => void report.refetch()}>{t('common.retry', { ns: 'common' })}</Button>
        </div>
      ) : report.data ? (
        <Results report={report.data} />
      ) : null}
    </div>
  )
}

function Results({ report }: { report: VatReport }) {
  const { t } = useTranslation(['reports', 'common'])
  const due = report.vatDueLbp

  return (
    <div className={styles.results}>
      {!report.registered && (
        <p className={styles.planNote} role="status">
          {t('Vat_NotRegistered')} <Link to="/settings/store">{t('Vat_OpenSettings')}</Link>
        </p>
      )}

      <div className={styles.tiles}>
        <StatTile label={t('Vat_Output')} value={lbp(report.outputVatLbp)} sub={t('Vat_OutputSub')} />
        <StatTile label={t('Vat_Input')} value={lbp(report.inputVatLbp)} sub={t('Vat_InputSub')} />
        <StatTile
          label={due >= 0 ? t('Vat_Due') : t('Vat_Credit')}
          value={lbp(Math.abs(due))}
          tone={due > 0 ? 'danger' : due < 0 ? 'success' : 'default'}
          sub={report.vatNumber ? t('Vat_Number', { value: report.vatNumber }) : undefined}
        />
      </div>

      {report.salesMissingLbp + report.purchasesMissingLbp > 0 && (
        <p className={styles.planNote} role="status">
          {t('Vat_MissingLbp', { count: report.salesMissingLbp + report.purchasesMissingLbp })}
        </p>
      )}
      {report.purchasesWithoutSupplierVatNumber > 0 && (
        <p className={styles.planNote} role="status">
          {t('Vat_NoSupplierNumber', { count: report.purchasesWithoutSupplierVatNumber })}
        </p>
      )}

      <CurrencyTable title={t('Vat_Sales')} rows={report.sales} empty={t('Vat_NoSales')} />
      <CurrencyTable title={t('Vat_Purchases')} rows={report.purchases} empty={t('Vat_NoPurchases')} />
      <CurrencyTable title={t('Vat_Expenses')} rows={report.expenses} empty={t('Vat_NoExpenses')} />
    </div>
  )
}

function CurrencyTable({ title, rows, empty }: { title: string; rows: readonly VatReportCurrency[]; empty: string }) {
  const { t } = useTranslation('reports')
  const money = (row: VatReportCurrency, value: number) => formatMoney(value, row.currencyNotation)
  const columns: Column<VatReportCurrency>[] = [
    { key: 'currency', header: t('Vat_Currency'), required: true, cell: (r) => <strong>{r.currencyCode}</strong> },
    { key: 'count', header: t('Vat_Documents'), align: 'end', hideBelow: 700, cell: (r) => formatNumber(r.count, 0) },
    { key: 'standard', header: t('Vat_Standard'), align: 'end', cell: (r) => money(r, r.standard) },
    { key: 'zero', header: t('Vat_ZeroRated'), align: 'end', hideBelow: 900, cell: (r) => money(r, r.zeroRated) },
    { key: 'exempt', header: t('Vat_Exempt'), align: 'end', hideBelow: 900, cell: (r) => money(r, r.exempt) },
    { key: 'vat', header: t('Vat_Vat'), align: 'end', required: true, cell: (r) => <strong>{money(r, r.vat)}</strong> },
    { key: 'total', header: t('Vat_Total'), align: 'end', hideBelow: 700, cell: (r) => money(r, r.total) },
  ]

  return (
    <section className={styles.card}>
      <h2 className={styles.cardTitle}>{title}</h2>
      <DataTable<VatReportCurrency> caption={title} columns={columns} rows={[...rows]} rowKey={(r) => r.currencyCode} emptyTitle={empty} />
    </section>
  )
}
