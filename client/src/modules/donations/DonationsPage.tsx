import { useCallback, useId, useRef, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { isApiError } from '@/api/http'
import { Permissions } from '@/api/permissions'
import { useCan } from '@/core/permissions/permissions'
import { Button } from '@/ui/Button'
import { ChipGroup } from '@/ui/ChipGroup'
import { confirm } from '@/ui/confirm'
import { DataTable, type Column } from '@/ui/DataTable'
import { formatDate, formatMoney, formatQty, toDateInputValue } from '@/ui/format'
import { NumericInput } from '@/ui/form/NumericInput'
import { IconButton } from '@/ui/IconButton'
import { Modal, ModalBody, ModalFooter } from '@/ui/Modal'
import { PageHeader } from '@/ui/PageHeader'
import { Select, type SelectOption } from '@/ui/Select'
import { Skeleton } from '@/ui/Skeleton'
import { StatusBadge } from '@/ui/StatusBadge'
import { toast } from '@/ui/toast'
import { useReceiptPrinting } from '../_shared/receiptActions'
import { useDrawerStatus } from '../cash-drawer/useDrawerStatus'
import { productsApi, type ProductListItem } from '../products/api'
import {
  PAID_FROM,
  useCancelDonation,
  useCreateDonation,
  useDonationOptions,
  useDonations,
  type Donation,
  type DonationKind,
  type DonationPaidFrom,
} from './api'
import styles from './donations.module.css'

const today = () => toDateInputValue(new Date())

/**
 * `/app/donations`: what the shop gives away, goods or money. Goods leave stock with no sale and no money - nothing reaches the sales, the
 * VAT or the drawer - and come back when cancelled. Money comes out of the drawer (a cash drop) or the Whish wallet, or is recorded only.
 * Each has a paper to sign.
 */
export default function DonationsPage() {
  const { t } = useTranslation(['donations', 'common'])
  const canGive = useCan(Permissions.Products_Edit)
  const donations = useDonations()
  const cancel = useCancelDonation()
  const printing = useReceiptPrinting()
  const [creating, setCreating] = useState(false)

  const askCancel = async (d: Donation) => {
    const message =
      d.kind !== 'money' ? t('CancelMessage') : d.paidFrom === 'drawer' || d.paidFrom === 'whish' ? t(`CancelMoneyStays_${d.paidFrom}`) : t('CancelMoneyMessage')
    const ok = await confirm({ title: t('CancelTitle', { number: d.number }), message, confirmLabel: t('CancelConfirm'), danger: true })
    if (!ok) return
    try {
      await cancel.mutateAsync({ id: d.id, reason: null })
      toast.success(t('Cancelled'))
    } catch (e) {
      toast.error(isApiError(e) ? e.message : t('SaveFailed'))
    }
  }

  const columns: Column<Donation>[] = [
    { key: 'date', header: t('Date'), cell: (d) => formatDate(d.date) },
    { key: 'number', header: t('Number'), required: true, cell: (d) => <strong><bdi dir="ltr">{d.number}</bdi></strong> },
    { key: 'recipient', header: t('Recipient'), cell: (d) => (d.recipient ? <bdi>{d.recipient}</bdi> : <span className={styles.muted}>—</span>) },
    {
      key: 'items',
      header: t('Items'),
      hideBelow: 800,
      cell: (d) => (
        <span className={styles.muted}>
          {d.kind === 'money'
            ? t('MoneyLine', { amount: formatMoney(d.amount ?? 0, d.currencyNotation ?? ''), from: t(`PaidFrom_${d.paidFrom ?? 'other'}`) })
            : d.lines.map((l) => `${l.productName} × ${formatQty(l.quantity)}`).join(', ')}
        </span>
      ),
    },
    { key: 'cost', header: t('Value'), align: 'end', cell: (d) => formatMoney(d.totalCost, '') },
    {
      key: 'status',
      header: t('Status'),
      cell: (d) => <StatusBadge tone={d.status === 'cancelled' ? 'neutral' : 'success'} label={d.status === 'cancelled' ? t('StatusCancelled') : t('StatusRecorded')} />,
    },
    {
      key: 'actions',
      header: '',
      align: 'end',
      cell: (d) => (
        <span className={styles.actions}>
          <Button variant="ghost" loading={printing.busy} onClick={() => void printing.print(`/donations/${d.id}/print`, `/donations/${d.id}/pdf`, `${d.number}.pdf`)}>
            {t('Print')}
          </Button>
          <Button variant="ghost" onClick={() => void printing.downloadPdf(`/donations/${d.id}/pdf`, `${d.number}.pdf`)}>
            {t('Pdf')}
          </Button>
          {canGive && d.status !== 'cancelled' && (
            <Button variant="ghost" onClick={() => void askCancel(d)} disabled={cancel.isPending}>
              {t('CancelDonation')}
            </Button>
          )}
        </span>
      ),
    },
  ]

  return (
    <div className={styles.page}>
      <PageHeader title={t('Title')} primaryActionLabel={canGive ? t('NewDonation') : undefined} onPrimaryAction={canGive ? () => setCreating(true) : undefined} />
      <p className={styles.intro}>{t('Intro')}</p>
      <section className={styles.card}>
        {donations.isPending ? (
          <Skeleton height={220} />
        ) : donations.isError ? (
          <p role="alert">{donations.error.message}</p>
        ) : (
          <DataTable<Donation> caption={t('Title')} columns={columns} rows={donations.data} rowKey={(d) => d.id} emptyTitle={t('None')} />
        )}
      </section>
      {creating && <NewDonationDialog onClose={() => setCreating(false)} />}
    </div>
  )
}

interface Line {
  productId: number
  name: string
  unit: string | null
  stock: number
  quantity: number | null
}

function NewDonationDialog({ onClose }: { onClose: () => void }) {
  const { t } = useTranslation('donations')
  const create = useCreateDonation()
  const drawer = useDrawerStatus()
  const found = useRef(new Map<number, ProductListItem>())
  const [kind, setKind] = useState<DonationKind>('goods')
  const options = useDonationOptions(kind === 'money')
  const [amount, setAmount] = useState<number | null>(null)
  const [currencyChoice, setCurrency] = useState<number | null>(null)
  const [paidFromChoice, setPaidFrom] = useState<DonationPaidFrom | null>(null)
  const [lines, setLines] = useState<Line[]>([])
  const [recipient, setRecipient] = useState('')
  const [notes, setNotes] = useState('')
  const [day, setDay] = useState(today)
  const [error, setError] = useState<string | null>(null)
  const ids = { recipient: useId(), notes: useId(), day: useId(), amount: useId() }

  const loadProducts = useCallback(async (q: string, page: number) => {
    const list = await productsApi.list({ q, page, pageSize: 30, sort: 'name', dir: 'asc', categoryId: null, status: 'active', stock: 'all' })
    list.items.forEach((p) => found.current.set(p.id, p))
    return {
      items: list.items.map((p) => ({ value: p.id, label: p.name, hint: `${p.barcode} · ${t('InStock', { qty: formatQty(p.stockQuantity) })}` })),
      hasMore: list.page * list.pageSize < list.total,
    }
  }, [t])

  const addProduct = (option: SelectOption<number> | null) => {
    const p = option ? found.current.get(option.value) : undefined
    if (!p) return
    setLines((current) =>
      current.some((l) => l.productId === p.id)
        ? current.map((l) => (l.productId === p.id ? { ...l, quantity: (l.quantity ?? 0) + 1 } : l))
        : [...current, { productId: p.id, name: p.name, unit: p.unit ?? null, stock: p.stockQuantity, quantity: 1 }],
    )
  }

  const currencyId = currencyChoice ?? options.data?.defaultCurrencyId ?? null
  const currency = options.data?.currencies.find((c) => c.id === currencyId)
  // Cash at the counter is the usual case: the drawer while it is open, otherwise "other" until the person picks.
  const paidFrom: DonationPaidFrom = paidFromChoice ?? (drawer.isOpen ? 'drawer' : 'other')

  const submitMoney = async () => {
    if (!amount || amount <= 0) return setError(t('ErrAmount'))
    if (currencyId === null) return setError(t('ErrCurrency'))
    if (paidFrom === 'drawer' && !drawer.isOpen) return setError(t('ErrDrawerClosed'))
    if (paidFrom === 'whish' && options.data && !options.data.hasWhishWallet) return setError(t('ErrNoWhish'))
    try {
      const saved = await create.mutateAsync({ kind: 'money', day, recipient: recipient.trim() || null, notes: notes.trim() || null, amount, currencyId, paidFrom })
      toast.success(t('Saved', { number: saved.number }))
      onClose()
    } catch (e) {
      setError(isApiError(e) ? e.message : t('SaveFailed'))
    }
  }

  const submit = async () => {
    setError(null)
    if (kind === 'money') return submitMoney()
    if (lines.length === 0) return setError(t('ErrNoLines'))
    if (lines.some((l) => !l.quantity || l.quantity <= 0)) return setError(t('ErrQuantity'))
    const over = lines.find((l) => (l.quantity ?? 0) > l.stock)
    if (over) return setError(t('ErrStock', { name: over.name, qty: formatQty(over.stock) }))
    try {
      const saved = await create.mutateAsync({
        kind: 'goods',
        day,
        recipient: recipient.trim() || null,
        notes: notes.trim() || null,
        lines: lines.map((l) => ({ productId: l.productId, quantity: l.quantity ?? 0 })),
      })
      toast.success(t('Saved', { number: saved.number }))
      onClose()
    } catch (e) {
      setError(isApiError(e) ? e.message : t('SaveFailed'))
    }
  }

  return (
    <Modal onClose={create.isPending ? () => undefined : onClose} width={620} title={t('NewDonation')}>
      <ModalBody>
        <div className={styles.form}>
          <ChipGroup
            size="sm"
            aria-label={t('Kind')}
            options={[
              { value: 'goods', label: t('KindGoods') },
              { value: 'money', label: t('KindMoney') },
            ]}
            value={kind}
            onChange={(v) => {
              setKind(v as DonationKind)
              setError(null)
            }}
          />
          <p className={styles.muted}>{kind === 'money' ? t('NewMoneyHint') : t('NewHint')}</p>
          {error && (
            <p role="alert" className={styles.error}>
              {error}
            </p>
          )}
          <div className={styles.row}>
            <label className={styles.field} htmlFor={ids.recipient}>
              {t('Recipient')}
              <input id={ids.recipient} className={styles.input} value={recipient} maxLength={150} placeholder={t('RecipientPlaceholder')} onChange={(e) => setRecipient(e.target.value)} />
            </label>
            <label className={styles.field} htmlFor={ids.day}>
              {t('Date')}
              <input id={ids.day} type="date" className={styles.input} value={day} max={today()} onChange={(e) => setDay(e.target.value)} />
            </label>
          </div>
          {kind === 'money' ? (
            <>
              <div className={styles.row}>
                <label className={styles.field} htmlFor={ids.amount}>
                  {t('Amount')}
                  <NumericInput id={ids.amount} value={amount} onChange={setAmount} decimals={2} padDecimals min={0} prefix={currency?.notation} selectOnFocus />
                </label>
                <span className={styles.field}>
                  {t('Currency')}
                  <Select<number>
                    aria-label={t('Currency')}
                    options={(options.data?.currencies ?? []).map((c) => ({ value: c.id, label: `${c.code} (${c.notation})` }))}
                    value={currency ? { value: currency.id, label: `${currency.code} (${currency.notation})` } : null}
                    onChange={(o) => o && setCurrency(o.value)}
                  />
                </span>
              </div>
              <span className={styles.field}>
                {t('PaidFrom')}
                <ChipGroup
                  size="sm"
                  aria-label={t('PaidFrom')}
                  options={PAID_FROM.map((p) => ({ value: p, label: t(`PaidFrom_${p}`) }))}
                  value={paidFrom}
                  onChange={(v) => setPaidFrom(v as DonationPaidFrom)}
                />
                <span className={styles.muted}>{t(`PaidFromHint_${paidFrom}`)}</span>
              </span>
            </>
          ) : (
            <>
            <span className={styles.field}>
              {t('AddProduct')}
              <Select<number> aria-label={t('AddProduct')} value={null} onChange={addProduct} loadPage={loadProducts} placeholder={t('SearchProduct')} />
            </span>
            {lines.length > 0 && (
              <ul className={styles.lines}>
                {lines.map((l) => (
                  <li key={l.productId}>
                    <span>
                      <strong><bdi>{l.name}</bdi></strong>
                      <span className={styles.muted}> · {t('InStock', { qty: formatQty(l.stock) })}</span>
                    </span>
                    <span className={styles.actions}>
                      <span className={styles.qty}>
                        <NumericInput
                          value={l.quantity}
                          onChange={(quantity) => setLines((current) => current.map((x) => (x.productId === l.productId ? { ...x, quantity } : x)))}
                          decimals={3}
                          min={0}
                          suffix={l.unit && l.unit !== 'piece' ? l.unit : undefined}
                          aria-label={`${t('Quantity')}: ${l.name}`}
                        />
                      </span>
                      <IconButton icon="trash" tone="danger" label={t('RemoveLine', { name: l.name })} onClick={() => setLines((current) => current.filter((x) => x.productId !== l.productId))} />
                    </span>
                  </li>
                ))}
              </ul>
            )}
            </>
          )}
          <label className={styles.field} htmlFor={ids.notes}>
            {t('Notes')}
            <input id={ids.notes} className={styles.input} value={notes} maxLength={500} onChange={(e) => setNotes(e.target.value)} />
          </label>
        </div>
      </ModalBody>
      <ModalFooter>
        <Button variant="ghost" onClick={onClose} disabled={create.isPending}>
          {t('Cancel')}
        </Button>
        <Button variant="primary" onClick={() => void submit()} loading={create.isPending}>
          {t('Give')}
        </Button>
      </ModalFooter>
    </Modal>
  )
}
