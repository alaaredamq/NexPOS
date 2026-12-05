import { memo, useState, type CSSProperties, type MouseEvent, type ReactNode } from 'react'
import { useTranslation } from 'react-i18next'
import { categoryColor } from '../../_shared/categoryPalette'
import { Icon } from '@/ui/Icon'
import { formatMoney, formatQty } from '@/ui/format'
import type { PosProduct } from './api'
import { stockLevel } from './stock'
import { monogram, type TileLayout } from './tileLayout'
import styles from './catalog.module.css'

interface ProductTileProps {
  product: PosProduct
  onPress: (product: PosProduct) => void
  /** Right-click (or the Menu key) on the key. */
  onMenu?: (product: PosProduct, event: MouseEvent) => void
  /** `compact` (default): name and price only. `pictures`: a picture (or lettered tile) on top of the same name and price. */
  layout?: TileLayout
  /** The product form's preview: the picture is shown as is, even for a product with no stock yet (it is there to judge the picture). */
  preview?: boolean
}

/**
 * A product key. Compact: name, a dashed tear rule, then price and stock, under a band in the category's palette colour (the same one the
 * dashboard donut uses). With pictures: the product's picture fills the top of the key and the category band sits under it; a product
 * without a picture (or whose picture fails to load) gets its initials on a tint of the category colour instead, so every key is the same
 * height and lines up with its neighbours. The name always reserves two lines for the same reason.
 * A sold-out key stays pressable: the cashier may still sell it, and the cart/checkout ask before selling past zero.
 */
export const ProductTile = memo(function ProductTile({ product, onPress, onMenu, layout = 'compact', preview = false }: ProductTileProps) {
  const { t } = useTranslation(['pos', 'common'])
  const level = stockLevel(product)
  const style = { '--tile-accent': categoryColor(product.categoryName) } as CSSProperties
  const unit = product.unitKind === 'count' ? t('units', { ns: 'pos' }) : (product.unit ?? '')
  const pack = product.isPack && <span className={styles.packBadge}>{t('PackOf', { ns: 'common', 0: product.packSize ?? 0 })}</span>

  return (
    <button
      type="button"
      className={`${styles.tile} no-select`}
      style={style}
      data-stock={level}
      data-layout={layout}
      data-preview={preview || undefined}
      onClick={() => onPress(product)}
      onContextMenu={onMenu ? (e) => onMenu(product, e) : undefined}
    >
      {layout === 'pictures' && <TileMedia key={product.imageUrl ?? ''} name={product.name} imageUrl={product.imageUrl}>{pack}</TileMedia>}
      <span className={styles.tileName}>
        {product.name}
        {layout === 'compact' && pack}
      </span>
      <span className={styles.tileFoot}>
        <span className={styles.tilePrice}>{formatMoney(product.sellingPrice, product.currencyNotation)}</span>
        <span className={styles.tileStock} data-level={level}>
          {level === 'ok' ? (
            <>
              <span className={styles.stockDot} aria-hidden="true" />
              <span>{formatQty(product.stockQuantity)}</span>
              <span className={styles.stockUnit}>{unit}</span>
            </>
          ) : (
            <>
              <Icon name={level === 'out' ? 'error' : 'warning'} size={12} />
              <span>{level === 'out' ? t('OutOfStock', { ns: 'common' }) : t('LowStock', { ns: 'common' })}</span>
            </>
          )}
        </span>
      </span>
    </button>
  )
})

/**
 * The top of a picture key. The lettered tile is always drawn underneath, so it shows while the picture loads (no blank flash on a slow
 * network) and stays when there is no picture or it cannot be loaded. The picture fades in over it once decoded.
 */
function TileMedia({ name, imageUrl, children }: { name: string; imageUrl?: string | null; children?: ReactNode }) {
  const [state, setState] = useState<'loading' | 'loaded' | 'failed'>('loading')
  const showImage = Boolean(imageUrl) && state !== 'failed'

  return (
    <span className={styles.tileMedia} data-picture={showImage ? state : 'none'}>
      <span className={styles.tileMonogram} aria-hidden="true">
        {monogram(name)}
      </span>
      {showImage && (
        <img
          className={styles.tileImage}
          src={imageUrl ?? undefined}
          alt=""
          loading="lazy"
          decoding="async"
          draggable={false}
          onLoad={() => setState('loaded')}
          onError={() => setState('failed')}
        />
      )}
      {children}
    </span>
  )
}
