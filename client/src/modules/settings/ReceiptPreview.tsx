import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { formatDateTime } from '@/ui/format'
import styles from './settings.module.css'

export interface ReceiptPreviewValues {
  storeName: string
  addressLine1: string
  addressLine2: string
  phone: string
  taxId: string
  website: string
  receiptFooterMessage: string
  footerLine1: string
  footerLine2: string
  footerLine3: string
  vatRegistered?: boolean
  vatRatePercent?: number | null
}

/** Keeps a phone number, tax id or URL in one left-to-right run inside Arabic text (Unicode isolates). */
const ltr = (text: string) => `\u2066${text}\u2069`

/** The VAT lines under the preview's 10.00 total: the VAT is inside it, as on the printed slip. */
function VatLines({ rate }: { rate: number }) {
  const { t } = useTranslation('settings')
  const vat = rate > 0 ? (10 * rate) / (100 + rate) : 0
  const pct = `${Number(rate.toFixed(2))}%`
  return (
    <>
      <p>{t('PreviewExclVat', { value: (10 - vat).toFixed(2) })}</p>
      <p>{t('PreviewVat', { rate: ltr(pct), value: vat.toFixed(2) })}</p>
      <p className={styles.slipCenter}>{t('PreviewPricesIncludeVat')}</p>
    </>
  )
}

/** A mock slip that follows the form as it is typed, so the owner sees where each line lands. The real receipt is printed by the server. */
export function ReceiptPreview({ values }: { values: ReceiptPreviewValues }) {
  const { t } = useTranslation('settings')
  const [now] = useState(() => formatDateTime(new Date().toISOString()))
  const v = values

  return (
    <div className={styles.slip} dir="auto" aria-label={t('ReceiptPreview')} role="img">
      <div className={styles.slipCenter}>
        <p className={styles.slipName}>{v.storeName || t('StoreName')}</p>
        {v.addressLine1 && <p>{v.addressLine1}</p>}
        {v.addressLine2 && <p>{v.addressLine2}</p>}
        {v.phone && <p>{t('PreviewPhone', { value: ltr(v.phone) })}</p>}
        {v.taxId && <p>{t(v.vatRegistered ? 'PreviewVatNumber' : 'PreviewTaxId', { value: ltr(v.taxId) })}</p>}
      </div>
      <hr className={styles.slipRule} />
      <p>{t('PreviewReceiptNo')}</p>
      <p>{t('PreviewDate', { date: ltr(now) })}</p>
      <p>{t('PreviewCustomer')}</p>
      <hr className={styles.slipRule} />
      <p>
        <strong>{t('PreviewProduct')}</strong>
      </p>
      <p>1 x 10.00 = 10.00</p>
      <hr className={styles.slipRule} />
      <p>
        <strong>{t('PreviewTotal')}</strong>
      </p>
      {v.vatRegistered && <VatLines rate={v.vatRatePercent ?? 0} />}
      <hr className={styles.slipRule} />
      <div className={styles.slipCenter}>
        {v.receiptFooterMessage && <p className={styles.slipThanks}>{v.receiptFooterMessage}</p>}
        {v.footerLine1 && <p>{v.footerLine1}</p>}
        {v.footerLine2 && <p>{v.footerLine2}</p>}
        {v.footerLine3 && <p>{v.footerLine3}</p>}
        {v.website && <p>{t('PreviewQuestions', { value: ltr(v.website) })}</p>}
      </div>
    </div>
  )
}
