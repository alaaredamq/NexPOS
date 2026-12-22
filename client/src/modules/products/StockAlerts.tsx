import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { Button } from '@/ui/Button'
import { Icon } from '@/ui/Icon'
import { formatNumber } from '@/ui/format'
import { useExpiryOverview } from '../expiry/api'
import type { StockFilter } from './api'
import styles from './ProductsList.module.css'

interface StockAlertsProps {
  lowStock: number
  outOfStock: number
  /** The stock filter the list shows now: the button of an alert that is already applied reads "Show all" instead. */
  stockFilter: StockFilter
  onShowStock: (filter: StockFilter) => void
}

/** How many product names an expiry alert lists before "and N more". */
const NAMES_SHOWN = 3

/**
 * The alerts above the products list (they were on the Inventory page before the two pages became one): products low on or out of
 * stock - a button filters the list right below - and stock that has expired or expires within the shop's alert period.
 * Nothing shows when all is well.
 */
export function StockAlerts({ lowStock, outOfStock, stockFilter, onShowStock }: StockAlertsProps) {
  const { t } = useTranslation('products')
  // Same query as the expiry page's first load, so opening that page next costs nothing.
  const expiry = useExpiryOverview(null, '')
  const e = expiry.data

  const due = e ? e.batches.filter((b) => b.status === 'expired' || b.status === 'soon') : []
  const names = [...new Set(due.map((b) => b.productName))]
  const shown = names.slice(0, NAMES_SHOWN)

  const showStock = lowStock + outOfStock > 0
  const showExpiry = due.length > 0
  if (!showStock && !showExpiry) return null

  const stockTarget: StockFilter = outOfStock > 0 && lowStock === 0 ? 'out' : 'low'

  return (
    <div className={styles.alerts}>
      {showStock && (
        <div className={styles.alert} data-tone={outOfStock > 0 ? 'danger' : 'warning'} role="status">
          <Icon name="warning" />
          <span className={styles.alertText}>
            {lowStock > 0 && <strong>{t('alerts.lowStock', { n: formatNumber(lowStock, 0) })}</strong>}
            {lowStock > 0 && outOfStock > 0 && ' · '}
            {outOfStock > 0 && <strong>{t('alerts.outOfStock', { n: formatNumber(outOfStock, 0) })}</strong>}
          </span>
          {stockFilter === 'all' ? (
            <Button onClick={() => onShowStock(stockTarget)}>
              {t('alerts.showThem')}
            </Button>
          ) : (
            <Button variant="ghost" onClick={() => onShowStock('all')}>
              {t('alerts.showAll')}
            </Button>
          )}
        </div>
      )}
      {showExpiry && e && (
        <div className={styles.alert} data-tone={e.expiredBatches > 0 ? 'danger' : 'warning'} role="status">
          <Icon name="calendar" />
          <span className={styles.alertText}>
            {e.expiredBatches > 0 && <strong>{t('alerts.expired', { n: formatNumber(e.expiredBatches, 0) })}</strong>}
            {e.expiredBatches > 0 && e.soonBatches > 0 && ' · '}
            {e.soonBatches > 0 && (
              <strong>{t('alerts.expiringSoon', { n: formatNumber(e.soonBatches, 0), days: e.alertDays })}</strong>
            )}
            <span className={styles.alertNames}>
              {' '}
              <bdi>{shown.join(t('alerts.separator'))}</bdi>
              {names.length > shown.length && ` ${t('alerts.andMore', { n: formatNumber(names.length - shown.length, 0) })}`}
            </span>
          </span>
          <Link className={styles.alertLink} to="/expiry">
            {t('alerts.openExpiry')}
          </Link>
        </div>
      )}
    </div>
  )
}
