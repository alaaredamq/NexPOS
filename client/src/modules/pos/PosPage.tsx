import { useCallback, useRef, useState, type MouseEvent } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate } from 'react-router-dom'
import { Permissions } from '@/api/permissions'
import { useCan } from '@/core/permissions/permissions'
import { LicenseBanner } from '@/shell/LicenseBanner'
import { copyText } from '@/ui/clipboard'
import { openContextMenu, separator, usePageContextMenu } from '@/ui/ContextMenu'
import { toast } from '@/ui/toast'
import { usePosCategories, type PosProduct } from './catalog/api'
import { CategoryChips } from './catalog/CategoryChips'
import { ProductGrid } from './catalog/ProductGrid'
import { TileLayoutSwitch } from './catalog/TileLayoutSwitch'
import { useTileLayout } from './catalog/tileLayout'
import { PosTopBar } from './layout/PosTopBar'
import { QuickActions } from './layout/QuickActions'
import { ShortcutsDialog } from './layout/ShortcutsDialog'
import { CartSlot, CheckoutSlot } from './layout/slotRegistry'
import { useShortcuts } from './layout/useShortcuts'
import { ProductSearch } from './search/ProductSearch'
import { PriceCheckDialog } from './scan/PriceCheckDialog'
import { ScanBar } from './scan/ScanBar'
import { posBus } from './slots'
import catalogStyles from './catalog/catalog.module.css'
import styles from './layout/layout.module.css'

/**
 * The till (route `/app/pos`, full screen, no rail). Two columns that mirror in Arabic by themselves: the cart (scan bar on top, then
 * the P3 cart slot) and the catalog (search, category chips, virtual tile grid, quick actions). P4's checkout slot hosts the dialogs.
 * Narrow screens stack the columns. See slots.ts for how the other tracks plug in.
 */
export default function PosPage() {
  const { t } = useTranslation('pos')
  const cartColumn = useRef<HTMLDivElement>(null)
  const [categoryId, setCategoryId] = useState<number | null>(null)
  const [mainScreenConfigured, setMainScreenConfigured] = useState(true)
  const [shopHasPictures, setShopHasPictures] = useState(false)
  const [tileLayout, setTileLayout] = useTileLayout(shopHasPictures)
  const [priceCheck, setPriceCheck] = useState(false)
  const [shortcuts, setShortcuts] = useState(false)
  const categories = usePosCategories()

  const openPriceCheck = useCallback(() => setPriceCheck(true), [])
  const closePriceCheck = useCallback(() => {
    setPriceCheck(false)
    posBus.focusScan()
  }, [])
  const closeShortcuts = useCallback(() => {
    setShortcuts(false)
    posBus.focusScan()
  }, [])
  const press = useCallback((product: PosProduct) => void posBus.addProduct({ product, quantity: 1, source: 'tile' }), [])

  const navigate = useNavigate()
  const canViewProducts = useCan(Permissions.Products_View)
  const canEditProducts = useCan(Permissions.Products_Edit)
  // Right-click on a product key: sell it, look it up, or copy its name / barcode.
  const tileMenu = useCallback(
    (product: PosProduct, event: MouseEvent) => {
      const copy = (text: string) => void copyText(text).then((ok) => ok && toast.success(t('Menu_Copied', { ns: 'common' })))
      openContextMenu(event, [
        { type: 'label', key: 'name', label: product.name },
        { key: 'add', label: t('Menu_AddToCart', { ns: 'common' }), icon: 'cart', onSelect: () => press(product) },
        separator('product'),
        ...(canViewProducts
          ? [
              { key: 'details', label: t('Menu_ProductDetails', { ns: 'common' }), icon: 'info' as const, onSelect: () => void navigate(`/products/${product.id}`) },
              { key: 'history', label: t('Menu_StockHistory', { ns: 'common' }), icon: 'history' as const, onSelect: () => void navigate(`/products/${product.id}/history`) },
            ]
          : []),
        ...(canEditProducts
          ? [{ key: 'edit', label: t('Menu_EditProduct', { ns: 'common' }), icon: 'edit' as const, onSelect: () => void navigate(`/products/${product.id}/edit`) }]
          : []),
        separator('copy'),
        { key: 'copy-name', label: t('Menu_CopyName', { ns: 'common' }), icon: 'copy', onSelect: () => copy(product.name) },
        ...(product.barcode
          ? [{ key: 'copy-barcode', label: t('Menu_CopyBarcode', { ns: 'common' }), icon: 'copy' as const, onSelect: () => copy(product.barcode ?? '') }]
          : []),
      ])
    },
    [t, press, navigate, canViewProducts, canEditProducts],
  )

  usePageContextMenu(() => [{ key: 'shortcuts', label: t('KeyboardShortcuts'), icon: 'keys', onSelect: () => setShortcuts(true) }])

  useShortcuts(openPriceCheck)

  return (
    <div className={styles.page}>
      <PosTopBar onShowShortcuts={() => setShortcuts(true)} onReviewCart={() => cartColumn.current?.scrollIntoView({ behavior: 'smooth', block: 'start' })} />
      <LicenseBanner />
      <main className={styles.frame}>
        <div ref={cartColumn} className={styles.cartColumn}>
          <ScanBar />
          <div className={styles.cartSlot}>
            <CartSlot />
          </div>
        </div>

        <section className={styles.catalogColumn} aria-label={t('ProductCatalog')}>
          <ProductSearch />
          <div className={catalogStyles.catalogBar}>
            <CategoryChips
              categories={categories.data ?? []}
              selected={categoryId}
              onSelect={setCategoryId}
              mainScreenConfigured={mainScreenConfigured}
            />
            {shopHasPictures && <TileLayoutSwitch value={tileLayout} onChange={setTileLayout} />}
          </div>
          <ProductGrid
            categoryId={categoryId}
            onPress={press}
            onMenu={tileMenu}
            onMainScreenKind={setMainScreenConfigured}
            layout={tileLayout}
            onHasPictures={setShopHasPictures}
          />
          <QuickActions onPriceCheck={openPriceCheck} />
        </section>
      </main>

      {CheckoutSlot && <CheckoutSlot />}
      {priceCheck && <PriceCheckDialog onClose={closePriceCheck} />}
      {shortcuts && <ShortcutsDialog onClose={closeShortcuts} />}
    </div>
  )
}
