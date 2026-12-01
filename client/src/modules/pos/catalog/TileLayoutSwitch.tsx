import { useTranslation } from 'react-i18next'
import { Icon } from '@/ui/Icon'
import type { TileLayout } from './tileLayout'
import styles from './catalog.module.css'

/** Two-way switch at the end of the chips row: keys with pictures, or compact keys (more on screen). Shown once the shop has pictures. */
export function TileLayoutSwitch({ value, onChange }: { value: TileLayout; onChange: (layout: TileLayout) => void }) {
  const { t } = useTranslation('pos')
  const options = [
    { layout: 'pictures', icon: 'image', label: t('tileLayoutPictures') },
    { layout: 'compact', icon: 'keys', label: t('tileLayoutCompact') },
  ] as const

  return (
    <div className={styles.layoutSwitch} role="group" aria-label={t('tileLayout')}>
      {options.map((option) => (
        <button
          key={option.layout}
          type="button"
          className={styles.layoutOption}
          aria-pressed={value === option.layout}
          aria-label={option.label}
          title={option.label}
          onClick={() => onChange(option.layout)}
        >
          <Icon name={option.icon} size={18} />
        </button>
      ))}
    </div>
  )
}
