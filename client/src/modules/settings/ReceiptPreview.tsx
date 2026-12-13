import { useMemo } from 'react'
import { useTranslation } from 'react-i18next'
import { useDebouncedValue } from '@/ui/hooks/useDebouncedValue'
import { useObjectUrl } from '@/ui/hooks/useObjectUrl'
import { Loader } from '@/ui/Loader'
import { useReceiptPreview, type StoreSettingsInput } from './api'
import styles from './settings.module.css'

/** A sample receipt that follows the form as it is typed, drawn by the server with the code that prints the real ones. */
export function ReceiptPreview({ values }: { values: StoreSettingsInput }) {
  const { t } = useTranslation('settings')
  // A new object on every render would restart the wait each time; the text of it only changes when a field does.
  const typed = useDebouncedValue(JSON.stringify(values), 350)
  const draft = useMemo(() => JSON.parse(typed) as StoreSettingsInput, [typed])
  const preview = useReceiptPreview(draft)
  const url = useObjectUrl(preview.data)

  if (url) return <img src={url} alt={t('ReceiptPreview')} className={styles.slip} />
  return preview.isError ? <p className={styles.error}>{t('ReceiptPreviewFailed')}</p> : <Loader />
}
