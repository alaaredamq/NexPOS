import { useCallback, useMemo, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link, useSearchParams } from 'react-router-dom'
import { isApiError } from '@/api/http'
import { BASIC_REPORT_DAYS, useIsPro } from '@/core/license/license'
import { Button } from '@/ui/Button'
import { DataTable, type Column } from '@/ui/DataTable'
import { DateRange, type DateRangeValue } from '@/ui/DateRange'
import { formatDate, formatDateTime, formatMoney, formatMoneyCompact, formatPercent, formatQty, toDateInputValue } from '@/ui/format'
import { PageHeader } from '@/ui/PageHeader'
import { Select, type SelectOption } from '@/ui/Select'
import { Skeleton } from '@/ui/Skeleton'
import { StatTile } from '@/ui/StatTile'
import { toast } from '@/ui/toast'
import { CATEGORY_COLORS } from '../_shared/categoryPalette'
import { TrendPanel } from '../_shared/charts/TrendPanel'
import { saveDownload } from '../_shared/saveDownload'
import { productsApi } from '../products/api'
import { productReportApi, useProductReport, type ProductPurchaseLine, type ProductReport, type ProductSaleLine, type Range } from './api'
import styles from './reports.module.css'

const ISO_DAY = /^\d{4}-\d{2}-\d{2}$/
const PAGE = 30

function lastDays(days: number): Range {
  const to = new Date()
  const from = new Date(to.getFullYear(), to.getMonth(), to.getDate() - (days - 1))
  return { from: toDateInputValue(from), to: toDateInputValue(to) }
}

/** Lines carry no id of their own (one receipt can hold the product twice): number them for the table. */
type Row<T> = T & { row: number }
const numbered = <T,>(lines: readonly T[]): Row<T>[] => lines.map((line, row) => ({ ...line, row }))

const daysIn = (r: Range) => Math.round((Date.parse(r.to) - Date.parse(r.from)) / 86_400_000) + 1

/** `3 Oct` for the chart's axis. */
function shortDay(date: string): string {
  const [y, m, d] = date.split('-').map(Number)
  const lang = document.documentElement.lang || 'en'
  return new Intl.DateTimeFormat(`${lang}-u-nu-latn`, { day: 'numeric', month: 'short' }).format(new Date(y ?? 1970, (m ?? 1) - 1, d ?? 1))
}

/** Product and period live in the URL (`?productId=12&from=…&to=…`), so the sales report and the product page can link straight here. */
function useParams(defaultDays: number) {
  const [search, setSearch] = useSearchParams()
  const productId = Number(search.get('productId')) || null
  const from = search.get('from') ?? ''
  const to = search.get('to') ?? ''
  const range = useMemo<Range>(() => (ISO_DAY.test(from) && ISO_DAY.test(to) && from <= to ? { from, to } : lastDays(defaultDays)), [from, to, defaultDays])
  const set = useCallback(
    (next: { productId: number | null; range: Range }) => {
      const params: Record<string, string> = {}
      if (next.productId) params.productId = String(next.productId)
      if (next.range.from && next.range.to) Object.assign(params, next.range)
      setSearch(params, { replace: true })
    },
    [setSearch],
  )
  return { productId, range, set }
}

/**
 * `/app/reports/product`: one product over a period - how much sold and for what, what it cost and the profit (net of VAT, main currency),
 * how its stock moved, its sales per day, and the sale and purchase lines behind those figures. Same period rules as the sales report.
 */
export default function ProductReportPage() {
  const { t } = useTranslation(['reports', 'common'])
  const pro = useIsPro()
  const { productId, range, set } = useParams(pro ? 30 : BASIC_REPORT_DAYS)
  const tooLong = !pro && daysIn(range) > BASIC_REPORT_DAYS
  const report = useProductReport(productId, range, !tooLong)
  const [picked, setPicked] = useState<SelectOption<number> | null>(null)
  const [exporting, setExporting] = useState(false)

  const loadProducts = useCallback(async (q: string, page: number) => {
    const list = await productsApi.list({ q, page, pageSize: PAGE, sort: 'name', dir: 'asc', categoryId: null, status: 'all', stock: 'all' })
    return {
      items: list.items.map((p) => ({ value: p.id, label: p.name, hint: p.barcode || undefined })),
      hasMore: list.page * list.pageSize < list.total,
    }
  }, [])

  const chosen: SelectOption<number> | null = productId
    ? picked?.value === productId
      ? picked
      : report.data
        ? { value: productId, label: report.data.name }
        : null
    : null

  const download = async () => {
    if (!productId) return
    setExporting(true)
    try {
      saveDownload(await productReportApi.csv(productId, range), `product-report_${productId}.csv`)
    } catch (e) {
      toast.error(isApiError(e) ? e.message : t('ExportFailed'))
    } finally {
      setExporting(false)
    }
  }

  return (
    <div className={styles.page}>
      <PageHeader title={t('Prod_Title')}>
        <Button loading={exporting} disabled={exporting || !report.data || tooLong} onClick={() => void download()}>
          {t('ExportCsv')}
        </Button>
      </PageHeader>
      <p className={styles.intro}>{t('Prod_Description')}</p>

      <section className={styles.filters} aria-label={t('Prod_Choose')}>
        <div className={styles.filterRow}>
          <div className={styles.picker}>
            <Select<number>
              aria-label={t('Prod_Choose')}
              value={chosen}
              onChange={(option) => {
                setPicked(option)
                set({ productId: option?.value ?? null, range })
              }}
              loadPage={loadProducts}
              placeholder={t('Prod_Choose')}
            />
          </div>
          <DateRange value={range} onChange={(next: DateRangeValue) => set({ productId, range: next })} yearPreset={pro} weekOnly={!pro} />
        </div>
      </section>

      {!productId ? (
        <p className={styles.empty}>{t('Prod_PickFirst')}</p>
      ) : tooLong ? (
        <p className={styles.planNote} role="status">{t('Plan_ReportsWeek', { ns: 'common' })}</p>
      ) : report.isPending ? (
        <Skeleton height={320} />
      ) : report.isError && !report.data ? (
        <div className={styles.error} role="alert">
          <span>{report.error.message}</span>
          <Button onClick={() => void report.refetch()}>{t('common.retry', { ns: 'common' })}</Button>
        </div>
      ) : report.data ? (
        <Results report={report.data} refreshing={report.isFetching} />
      ) : null}
    </div>
  )
}

function Results({ report: r, refreshing }: { report: ProductReport; refreshing: boolean }) {
  const { t } = useTranslation(['reports', 'common'])
  const money = (value: number) => formatMoney(value, r.currencyNotation)
  const qty = (value: number) => (r.unit ? `${formatQty(value)} ${r.unit}` : formatQty(value))
  const profitTone = r.profit < 0 ? 'danger' : r.profit > 0 ? 'success' : 'default'

  const saleColumns: Column<Row<ProductSaleLine>>[] = [
    { key: 'date', header: t('Date'), cell: (l) => formatDateTime(l.date) },
    { key: 'receipt', header: t('Prod_Receipt'), required: true, cell: (l) => <Link to={`/receipts/${l.receiptId}`}><bdi dir="ltr">{l.receiptNumber}</bdi></Link> },
    { key: 'customer', header: t('Prod_Customer'), hideBelow: 700, cell: (l) => (l.customer ? <bdi>{l.customer}</bdi> : <span className={styles.muted}>{t('Prod_WalkIn')}</span>) },
    { key: 'qty', header: t('QuantitySold'), align: 'end', cell: (l) => formatQty(l.quantity) },
    { key: 'price', header: t('Prod_UnitPrice'), align: 'end', hideBelow: 700, cell: (l) => formatMoney(l.unitPrice, l.currencyNotation) },
    { key: 'total', header: t('Prod_LineTotal'), align: 'end', required: true, cell: (l) => <strong>{formatMoney(l.total, l.currencyNotation)}</strong> },
  ]

  const purchaseColumns: Column<Row<ProductPurchaseLine>>[] = [
    { key: 'date', header: t('Date'), cell: (l) => formatDate(l.date) },
    { key: 'number', header: t('Prod_Purchase'), required: true, cell: (l) => <Link to={`/purchases/${l.purchaseId}`}><bdi dir="ltr">{l.number}</bdi></Link> },
    { key: 'supplier', header: t('Prod_Supplier'), hideBelow: 700, cell: (l) => <bdi>{l.supplier}</bdi> },
    { key: 'qty', header: t('Prod_Quantity'), align: 'end', cell: (l) => formatQty(l.quantity) },
    { key: 'cost', header: t('Prod_UnitCost'), align: 'end', hideBelow: 700, cell: (l) => formatMoney(l.unitCost, l.currencyNotation) },
    { key: 'total', header: t('Prod_LineTotal'), align: 'end', required: true, cell: (l) => <strong>{formatMoney(l.total, l.currencyNotation)}</strong> },
  ]

  const stock: { label: string; value: number; sign?: '+' | '-'; strong?: boolean }[] = [
    { label: t('Prod_StockOpening'), value: r.stock.opening, strong: true },
    { label: t('Prod_StockReceived'), value: r.stock.received, sign: '+' },
    { label: t('Prod_StockReturned'), value: r.stock.returned, sign: '+' },
    { label: t('Prod_StockAddedByHand'), value: r.stock.adjustedIn, sign: '+' },
    { label: t('Prod_StockSold'), value: r.stock.sold, sign: '-' },
    { label: t('Prod_StockRemovedByHand'), value: r.stock.adjustedOut, sign: '-' },
    { label: t('Prod_StockClosing'), value: r.stock.closing, strong: true },
  ]

  return (
    <div className={styles.results} data-refreshing={refreshing || undefined}>
      <h2 className={styles.cardTitle}>
        <Link to={`/products/${r.productId}`}><bdi>{r.name}</bdi></Link>
        {r.category && <span className={styles.muted}> · {r.category}</span>}
      </h2>

      <div className={styles.tiles}>
        <StatTile label={t('QuantitySold')} value={qty(r.quantitySold)} sub={t('Prod_Receipts', { count: r.receipts })} />
        <StatTile label={t('Prod_NetSales')} value={money(r.netSales)} sub={t('Prod_InclVat', { amount: money(r.salesInclVat) })} />
        <StatTile label={t('Prod_Cost')} value={money(r.costOfGoods)} />
        <StatTile
          label={t('Prod_Profit')}
          value={money(r.profit)}
          tone={profitTone}
          sub={r.marginPercent != null ? t('Prod_Margin', { percent: formatPercent(r.marginPercent) }) : undefined}
        />
        <StatTile
          label={t('AvgPrice')}
          value={r.averagePrice != null ? money(r.averagePrice) : '—'}
          sub={t('Prod_StockNow', { qty: qty(r.stockNow) })}
        />
      </div>

      {(r.estimatedCostLines > 0 || r.missingCostLines > 0) && (
        <p className={styles.planNote} role="status">
          {r.missingCostLines > 0 ? t('Prod_MissingCost', { count: r.missingCostLines }) : t('Prod_EstimatedCost', { count: r.estimatedCostLines })}
        </p>
      )}

      <div className={styles.split}>
        <section className={styles.card} aria-label={t('Prod_DailySales')}>
          <h2 className={styles.cardTitle}>{t('Prod_DailySales')}</h2>
          <TrendPanel
            series={[{ key: 'sales', name: t('Prod_NetSales'), color: CATEGORY_COLORS[0] }]}
            points={r.days.map((d) => ({ label: shortDay(d.date), title: `${formatDate(d.date)} · ${qty(d.quantity)}`, values: [d.netSales] }))}
            formatValue={money}
            formatTick={(v) => formatMoneyCompact(v, '')}
            ariaLabel={t('Prod_DailySales')}
            labelHeader={t('Date')}
            emptyText={t('NoSalesInRange')}
          />
        </section>

        <section className={styles.card} aria-labelledby="stock-title">
          <h2 className={styles.cardTitle} id="stock-title">{t('Prod_StockMovement')}</h2>
          <dl className={styles.stockList}>
            {stock.map((s) => (
              <div key={s.label} data-strong={s.strong || undefined}>
                <dt>{s.label}</dt>
                <dd dir="ltr">{s.sign && s.value !== 0 ? `${s.sign === '+' ? '+' : '−'}${qty(s.value)}` : qty(s.value)}</dd>
              </div>
            ))}
          </dl>
        </section>
      </div>

      <section className={styles.card}>
        <h2 className={styles.cardTitle}>{t('Prod_Sales')}</h2>
        {r.saleLineCount > r.saleLines.length && (
          <p className={styles.muted}>{t('Prod_NewestOnly', { shown: r.saleLines.length, count: r.saleLineCount })}</p>
        )}
        <DataTable<Row<ProductSaleLine>>
          caption={t('Prod_Sales')}
          columns={saleColumns}
          rows={numbered(r.saleLines)}
          rowKey={(l) => l.row}
          emptyTitle={t('NoSalesInRange')}
        />
      </section>

      <section className={styles.card}>
        <h2 className={styles.cardTitle}>{t('Prod_Purchases')}</h2>
        <DataTable<Row<ProductPurchaseLine>>
          caption={t('Prod_Purchases')}
          columns={purchaseColumns}
          rows={numbered(r.purchaseLines)}
          rowKey={(l) => l.row}
          emptyTitle={t('Prod_NoPurchases')}
        />
      </section>
    </div>
  )
}
