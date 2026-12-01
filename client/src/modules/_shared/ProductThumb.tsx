import { useState, type CSSProperties } from 'react'
import { monogram } from '../pos/catalog/tileLayout'
import { categoryColor } from './categoryPalette'
import styles from './ProductThumb.module.css'

interface ProductThumbProps {
  name: string
  imageUrl?: string | null
  /** Picks the tint of the lettered square shown when there is no picture (the same palette as the till's keys). */
  categoryName?: string | null
  /** Side in px (default 36). */
  size?: number
}

/**
 * A product's picture as a small rounded square, for lists and search results. Without a picture (or when it fails to load) it shows the
 * product's initials on a tint of its category colour: the same lettered tile the till's picture keys use, so a product looks alike everywhere.
 */
export function ProductThumb({ name, imageUrl, categoryName, size = 36 }: ProductThumbProps) {
  const [failedUrl, setFailedUrl] = useState<string | null>(null)
  const showImage = Boolean(imageUrl) && failedUrl !== imageUrl
  const style = { '--thumb-accent': categoryColor(categoryName ?? name), '--thumb-size': `${size}px` } as CSSProperties

  return (
    <span className={styles.thumb} style={style} data-picture={showImage} aria-hidden="true">
      {showImage ? (
        <img src={imageUrl ?? undefined} alt="" loading="lazy" decoding="async" draggable={false} onError={() => setFailedUrl(imageUrl ?? null)} />
      ) : (
        monogram(name)
      )}
    </span>
  )
}
