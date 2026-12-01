import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { Permissions } from '@/api/permissions'
import { useSession } from '@/core/auth/useSession'
import { useCan } from '@/core/permissions/permissions'
import { formatPercent } from '@/ui/format'
import { PageHeader } from '@/ui/PageHeader'
import { MoneyLayout } from './MoneyLayout'
import styles from './money.module.css'

/**
 * `/app/tax` - what VAT does in this shop and where each part of it is set. The old tax-rate table lived here, but nothing used its rates:
 * VAT is switched on and rated in store settings, set per category or product, and reported in the VAT return. So this page points there.
 */
export default function TaxesPage() {
  const { t } = useTranslation(['money', 'common'])
  const { vat } = useSession()
  const settings = useCan(Permissions.Settings_Manage)
  const categories = useCan(Permissions.Categories_View)
  const reports = useCan(Permissions.Reports_View)

  const links = [
    { to: '/settings/store', title: t('VatLinkSettings'), hint: t('VatLinkSettingsHint'), show: settings },
    { to: '/categories', title: t('VatLinkCategories'), hint: t('VatLinkCategoriesHint'), show: categories },
    { to: '/reports/vat', title: t('VatLinkReturn'), hint: t('VatLinkReturnHint'), show: reports },
  ].filter((link) => link.show)

  return (
    <div className={styles.page}>
      <PageHeader title={t('Vat')} />
      <MoneyLayout>
        <p className={vat.registered ? styles.note : styles.warn}>
          {vat.registered ? t('VatOn', { rate: formatPercent(vat.ratePercent, 2) }) : t('VatOff')}
        </p>
        <section className={styles.card} aria-labelledby="vat-how">
          <h2 id="vat-how" className={styles.cardTitle}>
            {t('VatHowTitle')}
          </h2>
          <ul className={styles.vatList}>
            <li>{t('VatHowPrices')}</li>
            <li>{t('VatHowProducts')}</li>
            <li>{t('VatHowReceipts')}</li>
          </ul>
        </section>
        {links.length > 0 && (
          <nav className={styles.tiles} aria-label={t('VatWhere')}>
            {links.map((link) => (
              <Link key={link.to} to={link.to} className={styles.linkCard}>
                <span className={styles.strong}>{link.title}</span>
                <span className={styles.muted}>{link.hint}</span>
              </Link>
            ))}
          </nav>
        )}
      </MoneyLayout>
    </div>
  )
}
