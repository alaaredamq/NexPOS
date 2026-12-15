import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/ui/Button'
import { ConfirmDialog } from '@/ui/ConfirmDialog'
import { useBecomeExtraPc } from './api'
import styles from './license.module.css'

/** For a PC that was set up as a shop of its own by mistake. Desktop app only: it has to start the server again in its other role. */
export function BecomeExtraPc() {
  const { t } = useTranslation('common')
  const become = useBecomeExtraPc()
  const [asking, setAsking] = useState(false)

  return (
    <section className={styles.section}>
      <h2 className={styles.heading}>{t('Pc_BecomeExtra_Title')}</h2>
      <p className={styles.hint}>{t('Pc_BecomeExtra_Body')}</p>
      <div>
        <Button onClick={() => setAsking(true)}>{t('Pc_BecomeExtra_Button')}</Button>
      </div>
      {asking && (
        <ConfirmDialog
          title={t('Pc_BecomeExtra_Button')}
          message={t('Pc_BecomeExtra_Confirm')}
          detail={t('Pc_BecomeExtra_Detail')}
          confirmLabel={t('Pc_BecomeExtra_Button')}
          danger
          onConfirm={async () => {
            await become.mutateAsync()
            setAsking(false)
          }}
          onCancel={() => setAsking(false)}
        />
      )}
    </section>
  )
}
