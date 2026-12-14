import { useTranslation } from 'react-i18next'
import { Link } from 'react-router-dom'
import { Permissions } from '@/api/permissions'
import { useCan } from '@/core/permissions/permissions'
import { formatNumber, formatPercent } from '@/ui/format'
import { useVatThreshold } from './api'
import styles from './reports.module.css'

/**
 * Tells a shop that is not registered for VAT when its sales of the last twelve months near or pass the LBP 5 billion at which the law
 * makes registration compulsory. Nothing for a registered shop, below 80%, or for a user who cannot see reports.
 */
export function VatThresholdNotice() {
  const { t } = useTranslation('reports')
  const canSee = useCan(Permissions.Reports_View)
  const status = useVatThreshold(canSee).data
  if (!status || status.level === 'ok') return null

  const values = {
    amount: `${formatNumber(status.turnoverLbp, 0)} LBP`,
    percent: formatPercent((status.turnoverLbp / status.thresholdLbp) * 100, 0),
    threshold: `${formatNumber(status.thresholdLbp, 0)} LBP`,
  }
  return (
    <p className={status.level === 'over' ? styles.thresholdOver : styles.thresholdNear} role="status" data-testid="vat-threshold">
      {status.level === 'over' ? t('Vat_ThresholdOver', values) : t('Vat_ThresholdNear', values)}{' '}
      <Link to="/settings/store">{t('Vat_OpenSettings')}</Link>
    </p>
  )
}
