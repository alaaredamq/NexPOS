import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { isApiError } from '@/api/http'
import { Button } from '@/ui/Button'
import { ConfirmDialog } from '@/ui/ConfirmDialog'
import { useSetShopNetwork, type ShopNetwork } from './api'
import styles from './license.module.css'

/** On the main PC: lets the shop's other PCs connect (Windows asks for permission once), and says what to type on them. */
export function NetworkSwitch({ network }: { network: ShopNetwork }) {
  const { t } = useTranslation('common')
  const set = useSetShopNetwork()
  const [stopping, setStopping] = useState(false)
  const blocked = network.enabled && !network.firewallOpen

  const error = set.error && (
    <p className={styles.alert} data-tone="danger" role="alert">
      {isApiError(set.error) ? set.error.message : t('common.actionFailed')}
    </p>
  )

  if (!network.enabled || blocked) {
    return (
      <div className={styles.network}>
        <p className={styles.alert} data-tone={blocked ? 'warning' : 'info'}>
          {t(blocked ? 'Pc_Network_Blocked' : 'Pc_Network_Off')}
        </p>
        {error}
        <div>
          <Button variant="primary" loading={set.isPending} onClick={() => set.mutate(true)}>
            {t(blocked ? 'Pc_Network_Fix' : 'Pc_Network_TurnOn')}
          </Button>
        </div>
      </div>
    )
  }

  return (
    <div className={styles.network}>
      <p className={styles.alert} data-tone="success">
        {t('Pc_Network_On')}
      </p>
      <dl className={styles.facts}>
        <dt>{t('Pc_Network_Name')}</dt>
        <dd className={styles.mono}>
          <bdi dir="ltr">{network.computerName}</bdi>
        </dd>
        {network.addresses.length > 0 && (
          <>
            <dt>{t('Pc_Network_Address')}</dt>
            <dd className={styles.mono}>
              <bdi dir="ltr">{network.addresses.join('  ·  ')}</bdi>
            </dd>
          </>
        )}
      </dl>
      {error}
      <div>
        <Button variant="ghost" onClick={() => setStopping(true)}>
          {t('Pc_Network_TurnOff')}
        </Button>
      </div>
      {stopping && (
        <ConfirmDialog
          title={t('Pc_Network_TurnOff')}
          message={t('Pc_Network_TurnOffConfirm')}
          confirmLabel={t('Pc_Network_TurnOff')}
          danger
          onConfirm={async () => {
            await set.mutateAsync(false)
            setStopping(false)
          }}
          onCancel={() => setStopping(false)}
        />
      )}
    </div>
  )
}
