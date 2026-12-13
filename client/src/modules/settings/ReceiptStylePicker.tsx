import { useController, type Control } from 'react-hook-form'
import { useTranslation } from 'react-i18next'
import { useObjectUrl } from '@/ui/hooks/useObjectUrl'
import { useReceiptPreview, type StoreSettings } from './api'
import { RECEIPT_STYLES, type ReceiptStyle } from './receiptStyles'
import styles from './settings.module.css'

interface Props {
  control: Control<StoreSettings>
  /** The saved details, for the small pictures: they show the shop's own name without being redrawn on every key. */
  saved: StoreSettings
  labelledBy: string
}

/** One picture per receipt style, as a radio group. The choice is part of the form: the big preview follows it, and Save keeps it. */
export function ReceiptStylePicker({ control, saved, labelledBy }: Props) {
  const { field } = useController({ control, name: 'receiptStyle' })

  return (
    <div className={styles.styleGrid} role="radiogroup" aria-labelledby={labelledBy}>
      {RECEIPT_STYLES.map((style) => (
        <StyleOption key={style} style={style} saved={saved} checked={field.value === style} onPick={() => field.onChange(style)} onBlur={field.onBlur} />
      ))}
    </div>
  )
}

function StyleOption({ style, saved, checked, onPick, onBlur }: { style: ReceiptStyle; saved: StoreSettings; checked: boolean; onPick: () => void; onBlur: () => void }) {
  const { t } = useTranslation('settings')
  const url = useObjectUrl(useReceiptPreview({ ...saved, receiptStyle: style }).data)
  const id = `receipt-style-${style}`

  return (
    <label className={styles.styleOption}>
      <span className={styles.stylePaper}>{url && <img src={url} alt="" />}</span>
      <span className={styles.styleName}>
        <input type="radio" name="receiptStyle" value={style} checked={checked} onChange={onPick} onBlur={onBlur} aria-labelledby={id} aria-describedby={`${id}-hint`} />
        <span id={id}>{t(`ReceiptStyle_${style}`)}</span>
      </span>
      <span id={`${id}-hint`} className={styles.styleHint}>
        {t(`ReceiptStyle_${style}_hint`)}
      </span>
    </label>
  )
}
