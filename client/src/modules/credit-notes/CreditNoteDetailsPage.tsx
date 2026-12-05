import { useTranslation } from 'react-i18next'
import { Link, useParams } from 'react-router-dom'
import { isApiError } from '@/api/http'
import { NotFoundPage } from '@/shell/pages/pages'
import { formatDateTime, formatMoney, formatNumber, formatQty } from '@/ui/format'
import { Button } from '@/ui/Button'
import { Loader } from '@/ui/Loader'
import { PageHeader } from '@/ui/PageHeader'
import { useReceiptPrinting } from '../_shared/receiptActions'
import sales from '../_shared/sales.module.css'
import { creditNotePaper, useCreditNote } from './api'
import styles from './creditNotes.module.css'

/** `/app/credit-notes/:id` - one return: what came back, what went back to the customer and how, and the VAT it gave back. */
export default function CreditNoteDetailsPage() {
  const { t } = useTranslation(['creditNotes', 'common'])
  const id = Number(useParams().id)
  const query = useCreditNote(id)
  const printing = useReceiptPrinting()

  if (!Number.isInteger(id) || id <= 0) return <NotFoundPage />
  if (query.isPending) return <Loader fullSection size="lg" />
  if (query.error) return isApiError(query.error) && query.error.status === 404 ? <NotFoundPage /> : <p role="alert">{query.error.message}</p>

  const n = query.data
  const money = (v: number) => formatMoney(v, n.currencyNotation)
  const paper = creditNotePaper(n)

  return (
    <div className={`${sales.page} ${sales.narrow}`}>
      <PageHeader title={n.number} back={{ to: '/credit-notes', label: t('BackToReturns') }}>
        <Button variant="primary" loading={printing.busy} onClick={() => void printing.print(paper.print, paper.pdf, paper.fileName)}>
          {t('Print')}
        </Button>
        <Button onClick={() => void printing.downloadPdf(paper.pdf, paper.fileName)}>{t('DownloadPdf')}</Button>
      </PageHeader>

      <div className={sales.layout}>
        <div className={sales.side}>
          <section className={sales.card} aria-label={t('Details')}>
            <h2 className={sales.cardTitle}>{t('Details')}</h2>
            <dl className={sales.grid}>
              <Item label={t('Date')}>{formatDateTime(n.date)}</Item>
              <Item label={t('Receipt')}>
                <Link className={sales.link} to={`/receipts/${n.receiptId}`}>
                  <bdi>{n.receiptNumber}</bdi>
                </Link>
              </Item>
              <Item label={t('Customer')}>{n.customerName ? <bdi>{n.customerName}</bdi> : <span className={styles.muted}>{t('WalkIn')}</span>}</Item>
              <Item label={t('RefundMethod')}>{t(`Method_${n.refundMethod}`)}</Item>
              <Item label={t('Reason')}>
                <bdi>{n.reason}</bdi>
              </Item>
              <Item label={t('MadeBy')}>{n.userName ? <bdi>{n.userName}</bdi> : '–'}</Item>
            </dl>
          </section>

          <section className={sales.card} aria-label={t('ReturnedItems')}>
            <h2 className={sales.cardTitle}>{t('ReturnedItems')}</h2>
            <div className={sales.scroll}>
              <table className={sales.lines}>
                <thead>
                  <tr>
                    <th scope="col">{t('Item')}</th>
                    <th scope="col" data-align="center">
                      {t('Quantity')}
                    </th>
                    <th scope="col" data-align="center">
                      {t('BackOnShelf')}
                    </th>
                    <th scope="col" data-align="end">
                      {t('Vat')}
                    </th>
                    <th scope="col" data-align="end">
                      {t('Refund')}
                    </th>
                  </tr>
                </thead>
                <tbody>
                  {n.items.map((i) => (
                    <tr key={i.receiptItemId}>
                      <td>
                        <strong>{i.productName}</strong>
                      </td>
                      <td data-align="center" className="tabular-nums">
                        {formatQty(i.quantity)}
                      </td>
                      <td data-align="center">{i.restocked ? t('Yes') : t('NoDamaged')}</td>
                      <td data-align="end" className="tabular-nums">
                        {i.vatTreatment && i.vatTreatment !== 'Standard' ? t(`Vat_${i.vatTreatment}`) : money(i.taxAmount)}
                      </td>
                      <td data-align="end" className="tabular-nums">
                        <strong>{money(i.amount)}</strong>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
            <dl className={sales.totals}>
              <div className={sales.grand}>
                <dt>{t('RefundTotalLabel')}</dt>
                <dd className="tabular-nums">{money(n.total)}</dd>
              </div>
              {n.taxAmount !== 0 && (
                <div>
                  <dt>{t('VatGivenBack')}</dt>
                  <dd className="tabular-nums">{money(n.taxAmount)}</dd>
                </div>
              )}
              {n.taxAmountLbp != null && n.currencyCode !== 'LBP' && (
                <div>
                  <dt>{t('VatGivenBackLbp')}</dt>
                  <dd className="tabular-nums" dir="ltr">
                    {formatNumber(n.taxAmountLbp, 0)} LBP
                  </dd>
                </div>
              )}
            </dl>
          </section>
        </div>
      </div>
    </div>
  )
}

function Item({ label, children }: { label: string; children: React.ReactNode }) {
  return (
    <div className={sales.item}>
      <dt className={sales.itemLabel}>{label}</dt>
      <dd className={sales.itemValue}>{children}</dd>
    </div>
  )
}
