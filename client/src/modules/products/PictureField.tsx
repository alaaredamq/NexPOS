import { useId, useRef, useState, type DragEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { Button } from '@/ui/Button'
import { Icon } from '@/ui/Icon'
import { ProductTile } from '../pos/catalog/ProductTile'
import type { PosProduct } from '../pos/catalog/api'
import { PICTURE_ACCEPT } from './picture'
import styles from './ProductForm.module.css'

interface PictureFieldProps {
  /** What the key shows now: the saved picture, a newly chosen one (an object URL), or null for the lettered tile. */
  imageUrl: string | null
  /** The product as the form holds it right now, so the preview key reads exactly like the till's. */
  preview: { name: string; price: number; notation: string; categoryName: string; stock: number; minStock: number; unit: string | null; unitKind: PosProduct['unitKind'] }
  /** True while a chosen file is being shrunk. */
  busy: boolean
  onPick: (file: File) => void
  onRemove: () => void
  /** Offered while there is a picture whose background has not been removed yet. */
  onRemoveBackground?: () => void
}

/**
 * The product's picture, shown as the actual till key it will become (same component, same size), so the owner sees the crop, the
 * category band and the lettered fallback before saving. Click "Choose picture" or drop a file on the key.
 */
export function PictureField({ imageUrl, preview, busy, onPick, onRemove, onRemoveBackground }: PictureFieldProps) {
  const { t } = useTranslation('products')
  const input = useRef<HTMLInputElement>(null)
  const hintId = useId()
  const [dragging, setDragging] = useState(false)

  const product = {
    id: 0,
    name: preview.name.trim() || t('picture.untitled'),
    barcode: '',
    categoryId: 0,
    categoryName: preview.categoryName,
    currencyId: 0,
    currencyNotation: preview.notation,
    sellingPrice: preview.price,
    supplierDiscountRate: 0,
    stockQuantity: preview.stock,
    minimumStock: preview.minStock,
    unit: preview.unit,
    unitKind: preview.unitKind,
    isPack: false,
    canChangePrice: true,
    imageUrl,
  } satisfies PosProduct

  const drop = (event: DragEvent) => {
    event.preventDefault()
    setDragging(false)
    const file = event.dataTransfer.files[0]
    if (file) onPick(file)
  }

  return (
    <div className={styles.picture}>
      <div
        className={styles.pictureStage}
        data-dragging={dragging}
        onDragOver={(event) => {
          event.preventDefault()
          setDragging(true)
        }}
        onDragLeave={() => setDragging(false)}
        onDrop={drop}
      >
        <div className={styles.pictureKey} inert aria-hidden="true">
          <ProductTile product={product} onPress={() => {}} layout="pictures" preview />
        </div>
        <span className={styles.pictureCaption}>{t('picture.onTheTill')}</span>
      </div>

      <div className={styles.pictureTools}>
        <Button loading={busy} onClick={() => input.current?.click()} aria-describedby={hintId}>
          {imageUrl ? t('picture.replace') : t('picture.choose')}
        </Button>
        {imageUrl && onRemoveBackground && (
          <Button onClick={onRemoveBackground}>
            <Icon name="wand" size={16} />
            {t('cutout.button')}
          </Button>
        )}
        {imageUrl && (
          <Button variant="ghost" onClick={onRemove}>
            {t('picture.remove')}
          </Button>
        )}
      </div>
      <p id={hintId} className={styles.muted}>
        {imageUrl ? t('picture.hintSet') : t('picture.hintEmpty')}
      </p>
      <input
        ref={input}
        type="file"
        accept={PICTURE_ACCEPT}
        hidden
        onChange={(event) => {
          const file = event.target.files?.[0]
          event.target.value = ''
          if (file) onPick(file)
        }}
      />
    </div>
  )
}
