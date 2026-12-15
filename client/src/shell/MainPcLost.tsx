import { useEffect, useState } from 'react'
import { useTranslation } from 'react-i18next'
import { onApiError } from '@/api/http'
import { queryClient } from '@/api/queryClient'
import { Loader } from '@/ui/Loader'
import styles from './MainPcLost.module.css'

/** What an extra PC's connector says about itself (`Web/ExtraPc/ConnectorHost.cs`). */
interface PcState {
  up: boolean
  refused: string | null
}

const CHECK_MS = 1_000

/**
 * On an extra PC, when the main PC stops answering: covers the screen with what is wrong and goes away by itself once it is back. The screen
 * underneath stays as it was, so a sale that was being rung up is still there. Never shown on the main PC, whose server does not send this code.
 */
export function MainPcLost() {
  const { t } = useTranslation('common')
  const [lost, setLost] = useState(false)

  useEffect(
    () =>
      onApiError((error) => {
        // Removed on the main PC: the connector has its own page for that, and shows it in place of any page.
        if (error.code === 'main_pc_refused') window.location.reload()
        else if (error.code === 'main_pc_unreachable') setLost(true)
      }),
    [],
  )

  useEffect(() => {
    if (!lost) return
    const timer = window.setInterval(async () => {
      try {
        const state = (await (await fetch('/_pc/state', { cache: 'no-store' })).json()) as PcState
        if (state.refused) return window.location.reload()
        if (!state.up) return
        setLost(false)
        void queryClient.invalidateQueries()
      } catch {
        // this PC's own app is restarting: keep trying
      }
    }, CHECK_MS)
    return () => window.clearInterval(timer)
  }, [lost])

  if (!lost) return null
  return (
    <div className={styles.cover} role="alertdialog" aria-modal="true" aria-labelledby="main-pc-lost" aria-describedby="main-pc-lost-text">
      <div className={styles.box}>
        <h2 id="main-pc-lost">{t('Pc_LostTitle')}</h2>
        <p id="main-pc-lost-text">{t('Pc_LostBody')}</p>
        <p>{t('Pc_LostCheck')}</p>
        <p className={styles.waiting}>
          <Loader size="sm" tone="primary" />
          {t('Pc_LostWaiting')}
        </p>
      </div>
    </div>
  )
}
