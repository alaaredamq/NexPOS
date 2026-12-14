import { useCallback, useMemo } from 'react'
import { useTranslation } from 'react-i18next'
import { useParams, useSearchParams } from 'react-router-dom'
import { Button } from '@/ui/Button'
import { DataTable, type Column } from '@/ui/DataTable'
import { DateRange } from '@/ui/DateRange'
import { formatDate, formatMoney, toDateInputValue } from '@/ui/format'
import { PageHeader } from '@/ui/PageHeader'
import { Skeleton } from '@/ui/Skeleton'
import { StatTile } from '@/ui/StatTile'
import { useReceiptPrinting } from '../receiptActions'
import { statementPath, useStatement, type Statement, type StatementEntry, type StatementParty, type StatementPeriod } from './api'
import styles from './statement.module.css'

const ISO_DAY = /^\d{4}-\d{2}-\d{2}$/

const today = () => toDateInputValue(new Date())

function month(offset: number): StatementPeriod {
  const now = new Date()
  return {
    from: toDateInputValue(new Date(now.getFullYear(), now.getMonth() + offset, 1)),
    to: toDateInputValue(offset === 0 ? now : new Date(now.getFullYear(), now.getMonth() + offset + 1, 0)),
  }
}

/** 1 January to today. */
function yearToDate(): StatementPeriod {
  const end = today()
  return { from: `${end.slice(0, 4)}-01-01`, to: end }
}

/** The period lives in the URL (`?from=…&to=…`); no `from` is the whole history, which is where a statement opens. */
function usePeriod() {
  const [search, setSearch] = useSearchParams()
  const from = search.get('from') ?? ''
  const to = search.get('to') ?? ''
  const period = useMemo<StatementPeriod>(() => {
    const end = ISO_DAY.test(to) ? to : today()
    return { from: ISO_DAY.test(from) && from <= end ? from : '', to: end }
  }, [from, to])
  const setPeriod = useCallback(
    (next: StatementPeriod) => setSearch(next.from ? { from: next.from, to: next.to } : { to: next.to }, { replace: true }),
    [setSearch],
  )
  return [period, setPeriod] as const
}

/** What a ledger line was, in the reader's language (the printed slip says the same in English). */
export function describeEntry(party: StatementParty, e: StatementEntry, t: (key: string) => string): string {
  const customer = party === 'customers'
  switch (e.kind) {
    case 'Sale':
      return t('Stmt_KindSale')
    case 'SaleReversal':
      return t('Stmt_KindSaleCancelled')
    case 'SaleTransfer':
      return e.amount > 0 ? t('Stmt_KindSaleMovedIn') : t('Stmt_KindSaleMovedOut')
    case 'SaleReturn':
      return t('Stmt_KindSaleReturn')
    case 'Purchase':
      return t('Stmt_KindPurchase')
    case 'Payment':
      return customer ? t('Stmt_KindPaymentReceived') : t('Stmt_KindPayment')
    case 'PaymentCancelled':
      return t('Stmt_KindPaymentCancelled')
    case 'ManualAdjustment':
      // A hand correction (money really paid is a Payment, with its voucher).
      return e.amount < 0 ? t('Stmt_KindCredit') : t('Stmt_KindCharge')
    default:
      return e.kind
  }
}

/**
 * `/customers/:id/statement` and `/suppliers/:id/statement`: a statement of account for a period - the balance at its start, every
 * movement with the balance after it, and the balance at its end - printable on the receipt printer or downloadable as a PDF to hand
 * or send to the customer / supplier.
 */
export function StatementPage({ party }: { party: StatementParty }) {
  const { t } = useTranslation('common')
  const id = Number(useParams().id)
  const [period, setPeriod] = usePeriod()
  const statement = useStatement(party, id, period)
  const printing = useReceiptPrinting()
  const data = statement.data

  const fileName = `statement-${id}-${period.to}.pdf`
  const back = party === 'customers' ? `/customers/${id}` : `/suppliers/${id}`

  const picks: { label: string; period: StatementPeriod }[] = [
    { label: t('Stmt_AllTime'), period: { from: '', to: today() } },
    { label: t('Stmt_ThisMonth'), period: month(0) },
    { label: t('Stmt_LastMonth'), period: month(-1) },
    { label: t('Stmt_Last3Months'), period: { from: month(-2).from, to: today() } },
    { label: t('Stmt_ThisYear'), period: yearToDate() },
  ]

  return (
    <div className={styles.page}>
      <PageHeader title={data ? `${t('Stmt_Title')}: ${data.name}` : t('Stmt_Title')} back={{ to: back, label: t('Stmt_Back') }}>
        <Button onClick={() => void printing.downloadPdf(statementPath(party, id, period, '/pdf'), fileName)} disabled={!data}>
          {t('Stmt_Pdf')}
        </Button>
        <Button
          variant="primary"
          loading={printing.busy}
          disabled={!data}
          onClick={() => void printing.print(statementPath(party, id, period, '/print'), statementPath(party, id, period, '/pdf'), fileName)}
        >
          {t('Stmt_Print')}
        </Button>
      </PageHeader>

      <section className={styles.card} aria-label={t('Stmt_Period')}>
        <h2 className={styles.cardTitle}>{t('Stmt_Period')}</h2>
        <div className={styles.row}>
          {picks.map((p) => (
            <Button
              key={p.label}
              variant={p.period.from === period.from && p.period.to === period.to ? 'primary' : 'ghost'}
              onClick={() => setPeriod(p.period)}
            >
              {p.label}
            </Button>
          ))}
        </div>
        <div className={styles.row}>
          <DateRange
            value={{ from: period.from, to: period.to }}
            onChange={(next) => setPeriod({ from: next.from, to: next.to || today() })}
            presets={false}
          />
        </div>
      </section>

      {statement.isPending ? (
        <Skeleton height={320} />
      ) : statement.isError && !data ? (
        <div className={styles.error} role="alert">
          <span>{statement.error.message}</span>
          <Button onClick={() => void statement.refetch()}>{t('common.retry')}</Button>
        </div>
      ) : data ? (
        <Body party={party} statement={data} refreshing={statement.isFetching} />
      ) : null}
    </div>
  )
}

function Body({ party, statement: s, refreshing }: { party: StatementParty; statement: Statement; refreshing: boolean }) {
  const { t } = useTranslation('common')
  const money = (value: number) => formatMoney(value, s.currencyNotation)
  const customer = party === 'customers'
  const closingLabel = customer
    ? s.closingBalance >= 0 ? t('Stmt_CustomerOwes') : t('Stmt_CustomerInCredit')
    : s.closingBalance >= 0 ? t('Stmt_WeOweSupplier') : t('Stmt_SupplierOwesUs')

  const columns: Column<StatementEntry>[] = [
    { key: 'date', header: t('Stmt_Date'), required: true, cell: (e) => formatDate(e.date) },
    {
      key: 'what',
      header: t('Stmt_Description'),
      required: true,
      cell: (e) => (
        <span className={styles.what}>
          <strong>{describeEntry(party, e, t)}</strong>
          {e.reference && <bdi dir="ltr">{e.reference}</bdi>}
          {e.note && <span className={styles.note}>{e.note}</span>}
        </span>
      ),
    },
    { key: 'added', header: customer ? t('Stmt_Charged') : t('Stmt_Bought'), align: 'end', cell: (e) => (e.amount > 0 ? money(e.amount) : '') },
    { key: 'off', header: t('Stmt_PaidOff'), align: 'end', cell: (e) => (e.amount < 0 ? money(-e.amount) : '') },
    { key: 'balance', header: t('Stmt_Balance'), align: 'end', required: true, cell: (e) => <strong>{money(e.balance)}</strong> },
  ]

  return (
    <div className={styles.results} data-refreshing={refreshing || undefined}>
      <div className={styles.tiles}>
        <StatTile
          label={t('Stmt_Opening')}
          value={money(s.openingBalance)}
          sub={s.from ? formatDate(s.from) : t('Stmt_FromStart')}
        />
        <StatTile label={customer ? t('Stmt_Charged') : t('Stmt_Bought')} value={money(s.increases)} />
        <StatTile label={t('Stmt_PaidOff')} value={money(s.decreases)} />
        <StatTile
          label={closingLabel}
          value={money(Math.abs(s.closingBalance))}
          sub={t('Stmt_AtDate', { date: formatDate(s.to) })}
          tone={s.closingBalance > 0 ? 'danger' : s.closingBalance < 0 ? 'success' : 'default'}
        />
      </div>

      {s.closingBalance !== s.balanceNow && (
        <p className={styles.note} role="status">
          {t('Stmt_BalanceToday', { amount: money(s.balanceNow) })}
        </p>
      )}

      <section className={styles.card}>
        <h2 className={styles.cardTitle}>{t('Stmt_Movements')}</h2>
        <DataTable<StatementEntry>
          caption={t('Stmt_Movements')}
          columns={columns}
          rows={s.entries}
          rowKey={(e) => e.id}
          emptyTitle={t('Stmt_NoEntries')}
        />
      </section>
    </div>
  )
}
