import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { isApiError } from '@/api/http'
import { Permissions } from '@/api/permissions'
import { useCan } from '@/core/permissions/permissions'
import { Button } from '@/ui/Button'
import { DataTable, type Column } from '@/ui/DataTable'
import { DateRange } from '@/ui/DateRange'
import { formatDate, formatDateTime, formatMoney, formatNumber, toDateInputValue } from '@/ui/format'
import { Field } from '@/ui/form/Field'
import field from '@/ui/form/field.module.css'
import { FormError } from '@/ui/form/FormError'
import { Modal, ModalBody, ModalFooter } from '@/ui/Modal'
import { PageHeader } from '@/ui/PageHeader'
import { Skeleton } from '@/ui/Skeleton'
import { StatTile } from '@/ui/StatTile'
import { StatusBadge } from '@/ui/StatusBadge'
import { toast } from '@/ui/toast'
import { saveDownload } from '../_shared/saveDownload'
import {
  useFileVatPeriod,
  useReopenVatPeriod,
  useVatFilings,
  useVatReport,
  vatReportApi,
  type Range,
  type VatFiling,
  type VatForm,
  type VatReport,
  type VatReportCurrency,
} from './api'
import { monthRange, quarterRange, useRangeParam } from './range'
import { VatThresholdNotice } from './VatThresholdNotice'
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
  const [printingForm, setPrintingForm] = useState(false)

  const downloadForm = async () => {
    setPrintingForm(true)
    try {
      saveDownload(await vatReportApi.formPdf(range), `vat-form_${range.from}_${range.to}.pdf`)
    } catch (e) {
      toast.error(isApiError(e) ? e.message : t('ExportFailed'))
    } finally {
      setPrintingForm(false)
    }
  }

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
        <Button loading={printingForm} disabled={printingForm || !report.data} onClick={() => void downloadForm()}>
          {t('Vat_FormPdf')}
        </Button>
        <Button loading={exporting} disabled={exporting || !report.data} onClick={() => void download()}>
          {t('Vat_ExportCsv')}
        </Button>
      </PageHeader>
      <p className={styles.intro}>{t('Vat_Description')}</p>
      <VatThresholdNotice />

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

      <Filings range={range} filedThrough={report.data?.filedThrough ?? null} carriedIn={report.data ? (report.data.form.filed ? 0 : report.data.form.box310) : null} />
    </div>
  )
}

function Results({ report }: { report: VatReport }) {
  const { t } = useTranslation(['reports', 'common'])
  const { form } = report

  return (
    <div className={styles.results}>
      {!report.registered && (
        <p className={styles.planNote} role="status">
          {t('Vat_NotRegistered')} <Link to="/settings/store">{t('Vat_OpenSettings')}</Link>
        </p>
      )}

      <div className={styles.tiles}>
        <StatTile
          label={t('Vat_Output')}
          value={lbp(report.outputVatLbp)}
          sub={report.returnsVatLbp !== 0 ? t('Vat_OutputLessReturns', { sales: lbp(report.salesVatLbp), returns: lbp(-report.returnsVatLbp) }) : t('Vat_OutputSub')}
        />
        <StatTile label={t('Vat_Input')} value={lbp(report.inputVatLbp)} sub={t('Vat_InputSub')} />
        <StatTile
          label={form.box350 > 0 ? t('Vat_Credit') : t('Vat_Due')}
          value={lbp(form.box350 > 0 ? form.box350 : form.box340)}
          tone={form.box340 > 0 ? 'danger' : form.box350 > 0 ? 'success' : 'default'}
          sub={form.box310 > 0 ? t('Vat_AfterCredit', { amount: lbp(form.box310) }) : report.vatNumber ? t('Vat_Number', { value: report.vatNumber }) : undefined}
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

      <DeclarationForm form={form} />

      <CurrencyTable title={t('Vat_Sales')} rows={report.sales} empty={t('Vat_NoSales')} />
      {report.returns.length > 0 && <CurrencyTable title={t('Vat_Returns')} rows={report.returns} empty="" />}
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

type FormRow = { box: string; label: string; amount?: number; due?: number; deductible?: number; total?: boolean; note?: string }

/**
 * Part one of the Ministry's periodic declaration (form ق1-2) box by box, to copy onto the paper: column 1 the amount before VAT,
 * column 2 the VAT due, column 3 the VAT deductible, then the tax calculation with the credit carried over (boxes 300 to 350).
 */
function DeclarationForm({ form }: { form: VatForm }) {
  const { t } = useTranslation('reports')
  const cell = (value: number | undefined, strong?: boolean) => (value === undefined ? '' : strong ? <strong>{lbp(value)}</strong> : lbp(value))
  const carriedNote = form.filed
    ? t('Vat_CarriedInFiled')
    : form.carriedInFrom && form.carriedInTo
      ? t('Vat_CarriedInFrom', { from: formatDate(form.carriedInFrom), to: formatDate(form.carriedInTo) })
      : undefined
  const rows: FormRow[] = [
    { box: '100', label: t('Vat_Box100'), amount: form.box100Amount, due: form.box100Vat },
    { box: '130', label: t('Vat_Box130'), amount: form.box130Amount },
    { box: '140', label: t('Vat_Box140'), amount: form.box140Amount },
    { box: '190', label: t('Vat_Box190'), amount: form.box190Amount, due: form.box190Vat, total: true },
    { box: '200', label: t('Vat_Box200'), amount: form.box200Amount, deductible: form.box200Vat },
    { box: '210', label: t('Vat_Box210'), amount: form.box210Amount, deductible: form.box210Vat },
    { box: '250', label: t('Vat_Box250'), amount: form.box250Amount, deductible: form.box250Vat, total: true },
    { box: '300', label: t('Vat_Box300'), amount: form.box300 },
    { box: '310', label: t('Vat_Box310'), amount: form.box310, note: carriedNote },
    { box: '330', label: t('Vat_Box330'), amount: form.box330 },
    form.box350 > 0
      ? { box: '350', label: t('Vat_Box350'), amount: form.box350, total: true }
      : { box: '340', label: t('Vat_Box340'), amount: form.box340, total: true },
  ]
  const columns: Column<FormRow>[] = [
    { key: 'box', header: t('Vat_FormBox'), required: true, cell: (r) => (r.total ? <strong>{r.box}</strong> : r.box) },
    {
      key: 'line',
      header: t('Vat_FormLine'),
      required: true,
      cell: (r) => (
        <>
          {r.total ? <strong>{r.label}</strong> : r.label}
          {r.note && <div className={styles.intro}>{r.note}</div>}
        </>
      ),
    },
    { key: 'amount', header: t('Vat_FormAmount'), align: 'end', required: true, cell: (r) => cell(r.amount, r.total) },
    { key: 'due', header: t('Vat_FormVatDue'), align: 'end', hideBelow: 700, cell: (r) => cell(r.due, r.total) },
    { key: 'deductible', header: t('Vat_FormVatDeductible'), align: 'end', hideBelow: 700, cell: (r) => cell(r.deductible, r.total) },
  ]

  return (
    <section className={styles.card} aria-label={t('Vat_Form')}>
      <h2 className={styles.cardTitle}>{t('Vat_Form')}</h2>
      <p className={styles.intro}>{t('Vat_FormIntro')}</p>
      {form.atTodaysRate > 0 && (
        <p className={styles.planNote} role="status">
          {t('Vat_AtTodaysRate', { count: form.atTodaysRate })}
        </p>
      )}
      {form.withoutLbp > 0 && (
        <p className={styles.planNote} role="status">
          {t('Vat_WithoutLbp', { count: form.withoutLbp })}
        </p>
      )}
      <DataTable<FormRow> caption={t('Vat_Form')} columns={columns} rows={rows} rowKey={(r) => r.box} emptyTitle="" pageSize={false} />
    </section>
  )
}

/**
 * The periods filed with the Ministry. Filing the period on screen keeps its figures and locks every day up to its end: a sale in it can
 * then only be returned (dated today), and no purchase or expense with VAT can land in it or be cancelled. Only the latest filing can be
 * reopened, with a reason that is kept.
 */
/** `carriedIn` is box 310 of the report on screen; null while it loads (filing waits for it). */
function Filings({ range, filedThrough, carriedIn }: { range: Range; filedThrough: string | null; carriedIn: number | null }) {
  const { t } = useTranslation(['reports', 'common'])
  const canManage = useCan(Permissions.Reports_Manage)
  const filings = useVatFilings()
  const [filing, setFiling] = useState(false)
  const [reopening, setReopening] = useState<VatFiling | null>(null)
  const [today] = useState(() => toDateInputValue(new Date()))
  const latest = filings.data?.find((f) => !f.reopenedAt)
  const blocked = range.to >= today ? t('Vat_FileNotOver') : filedThrough && range.from <= filedThrough ? t('Vat_FileOverlaps', { date: formatDate(filedThrough) }) : null

  const columns: Column<VatFiling>[] = [
    { key: 'period', header: t('Vat_Period'), required: true, cell: (f) => `${formatDate(f.from)} – ${formatDate(f.to)}` },
    { key: 'due', header: t('Vat_Due'), align: 'end', cell: (f) => (f.vatDueLbp < 0 ? t('Vat_CreditCarried', { amount: lbp(-f.vatDueLbp) }) : lbp(f.vatDueLbp)) },
    { key: 'reference', header: t('Vat_FilingReference'), hideBelow: 800, cell: (f) => (f.reference ? <bdi>{f.reference}</bdi> : '–') },
    { key: 'filed', header: t('Vat_FiledOn'), hideBelow: 900, cell: (f) => `${formatDateTime(f.filedAt)}${f.filedBy ? ` · ${f.filedBy}` : ''}` },
    {
      key: 'status',
      header: t('Vat_FilingStatus'),
      align: 'center',
      cell: (f) =>
        f.reopenedAt ? (
          <span title={f.reopenReason ?? undefined}>
            <StatusBadge tone="warning" label={t('Vat_FilingReopened')} />
          </span>
        ) : (
          <StatusBadge tone="success" label={t('Vat_FilingLocked')} />
        ),
    },
    {
      key: 'actions',
      header: '',
      align: 'end',
      cell: (f) =>
        canManage && latest?.id === f.id ? (
          <Button variant="ghost" onClick={() => setReopening(f)}>
            {t('Vat_Reopen')}
          </Button>
        ) : null,
    },
  ]

  return (
    <section className={styles.card} aria-label={t('Vat_Filings')}>
      <h2 className={styles.cardTitle}>{t('Vat_Filings')}</h2>
      <p className={styles.intro}>{filedThrough ? t('Vat_FiledThrough', { date: formatDate(filedThrough) }) : t('Vat_NothingFiled')}</p>
      {canManage && (
        <div className={styles.filterRow}>
          <Button variant="primary" disabled={blocked !== null || carriedIn === null} onClick={() => setFiling(true)}>
            {t('Vat_FileThisPeriod', { from: formatDate(range.from), to: formatDate(range.to) })}
          </Button>
          {blocked && <span className={styles.intro}>{blocked}</span>}
        </div>
      )}
      {filings.data && filings.data.length > 0 && (
        <DataTable<VatFiling> caption={t('Vat_Filings')} columns={columns} rows={filings.data} rowKey={(f) => f.id} emptyTitle={t('Vat_NothingFiled')} />
      )}
      {filing && carriedIn !== null && <FileDialog range={range} carriedIn={carriedIn} onClose={() => setFiling(false)} />}
      {reopening && <ReopenDialog filing={reopening} onClose={() => setReopening(null)} />}
    </section>
  )
}

function FileDialog({ range, carriedIn, onClose }: { range: Range; carriedIn: number; onClose: () => void }) {
  const { t } = useTranslation(['reports', 'common'])
  const file = useFileVatPeriod()
  const [reference, setReference] = useState('')
  const [credit, setCredit] = useState(String(carriedIn))
  const [errors, setErrors] = useState<string[]>([])

  const submit = async () => {
    setErrors([])
    try {
      const typed = Number(credit.replace(/[,\s]/g, ''))
      if (!Number.isFinite(typed) || typed < 0) return setErrors([t('VatFiling_bad_credit', { ns: 'common' })])
      await file.mutateAsync({ from: range.from, to: range.to, reference: reference.trim() || null, carriedInLbp: typed })
      toast.success(t('Vat_Filed', { from: formatDate(range.from), to: formatDate(range.to) }))
      onClose()
    } catch (e) {
      setErrors([isApiError(e) ? e.message : t('common.actionFailed', { ns: 'common' })])
    }
  }

  return (
    <Modal onClose={onClose} width={520} title={t('Vat_FileTitle', { from: formatDate(range.from), to: formatDate(range.to) })}>
      <ModalBody>
        <div className={styles.dialog}>
          <FormError messages={errors} />
          <p>{t('Vat_FileExplain')}</p>
          <Field label={t('Vat_FilingReference')} hint={t('Vat_FilingReferenceHint')}>
            {(a11y) => <input {...a11y} className={field.control} maxLength={100} value={reference} onChange={(e) => setReference(e.target.value)} autoFocus />}
          </Field>
          <Field label={t('Vat_CarriedIn')} hint={t('Vat_CarriedInHint')}>
            {(a11y) => <input {...a11y} className={field.control} inputMode="numeric" value={credit} onChange={(e) => setCredit(e.target.value)} />}
          </Field>
        </div>
      </ModalBody>
      <ModalFooter>
        <Button variant="ghost" onClick={onClose} disabled={file.isPending}>
          {t('common.cancel', { ns: 'common' })}
        </Button>
        <Button variant="primary" loading={file.isPending} onClick={() => void submit()}>
          {t('Vat_FileConfirm')}
        </Button>
      </ModalFooter>
    </Modal>
  )
}

function ReopenDialog({ filing, onClose }: { filing: VatFiling; onClose: () => void }) {
  const { t } = useTranslation(['reports', 'common'])
  const reopen = useReopenVatPeriod()
  const [reason, setReason] = useState('')
  const [errors, setErrors] = useState<string[]>([])

  const submit = async () => {
    if (!reason.trim()) return setErrors([t('Vat_ReopenReasonRequired')])
    setErrors([])
    try {
      await reopen.mutateAsync({ id: filing.id, reason: reason.trim() })
      toast.success(t('Vat_Reopened'))
      onClose()
    } catch (e) {
      setErrors([isApiError(e) ? e.message : t('common.actionFailed', { ns: 'common' })])
    }
  }

  return (
    <Modal onClose={onClose} width={520} title={t('Vat_ReopenTitle', { from: formatDate(filing.from), to: formatDate(filing.to) })}>
      <ModalBody>
        <div className={styles.dialog}>
          <FormError messages={errors} />
          <p>{t('Vat_ReopenExplain')}</p>
          <Field label={t('Vat_ReopenReason')} required>
            {(a11y) => <textarea {...a11y} className={field.control} rows={2} maxLength={500} value={reason} onChange={(e) => setReason(e.target.value)} autoFocus />}
          </Field>
        </div>
      </ModalBody>
      <ModalFooter>
        <Button variant="ghost" onClick={onClose} disabled={reopen.isPending}>
          {t('common.cancel', { ns: 'common' })}
        </Button>
        <Button variant="danger" loading={reopen.isPending} onClick={() => void submit()}>
          {t('Vat_Reopen')}
        </Button>
      </ModalFooter>
    </Modal>
  )
}
