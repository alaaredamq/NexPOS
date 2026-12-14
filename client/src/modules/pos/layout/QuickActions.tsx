import { useTranslation } from 'react-i18next'
import { Permissions } from '@/api/permissions'
import { useCan } from '@/core/permissions/permissions'
import { useState } from 'react'
import { usePageContextMenu } from '@/ui/ContextMenu'
import { CollectPaymentDialog } from '../customer/CollectPaymentDialog'
import { posBus, type PosCommand } from '../slots'
import styles from './layout.module.css'

interface QuickActionsProps {
  onPriceCheck: () => void
}

interface Action {
  id: string
  label: string
  hint: string
  /** The function key, when the action has one. */
  keys?: string
  run: () => void
}

/** The buttons under the product grid. Price check is the catalog's own; the others are commands the cart (P3) answers. */
export function QuickActions({ onPriceCheck }: QuickActionsProps) {
  const { t } = useTranslation('pos')
  const canSeeSales = useCan(Permissions.Orders_View)
  const canCollect = useCan(Permissions.Customers_CollectPayment)
  const [collecting, setCollecting] = useState(false)
  const command = (name: PosCommand) => () => void posBus.run(name)

  const actions: Action[] = [
    { id: 'retrieve', label: t('Retrieve'), hint: t('HeldCart'), keys: 'F4', run: command('retrieve') },
    { id: 'discount', label: t('Discount'), hint: t('Apply'), keys: 'F8', run: command('discount') },
    { id: 'price-check', label: t('PriceCheck'), hint: t('Check'), keys: 'F3', run: onPriceCheck },
    ...(canSeeSales ? [{ id: 'recent', label: t('LastSales'), hint: t('Reprint'), keys: 'F7', run: command('recentSales') }] : []),
    // A customer paying off their account, with no sale: no function key (they are all taken, and F10 / F12 belong to the window).
    ...(canCollect ? [{ id: 'collect', label: t('collectAction'), hint: t('collectActionHint'), run: () => setCollecting(true) }] : []),
  ]

  // The same commands on a right-click anywhere on the till that has no menu of its own.
  usePageContextMenu(() => actions.map((a) => ({ key: a.id, label: a.label, hint: a.keys, onSelect: a.run })))

  return (
    <div className={styles.quickActions}>
      {actions.map((action) => (
        <button key={action.id} type="button" className={styles.quickAction} onClick={action.run} data-testid={`quick-${action.id}`}>
          <span className={styles.quickLabel}>{action.label}</span>
          <span className={styles.quickHint}>{action.hint}</span>
          {action.keys && <kbd className={styles.kbd}>{action.keys}</kbd>}
        </button>
      ))}
      {collecting && <CollectPaymentDialog onClose={() => setCollecting(false)} />}
    </div>
  )
}
