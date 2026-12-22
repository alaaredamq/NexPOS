import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { useNavigate, useParams } from 'react-router-dom'
import { Permissions } from '@/api/permissions'
import { useIsPro } from '@/core/license/license'
import { Can, useCan } from '@/core/permissions/permissions'
import { Button } from '@/ui/Button'
import { Loader } from '@/ui/Loader'
import { PageHeader } from '@/ui/PageHeader'
import { StatusBadge } from '@/ui/StatusBadge'
import { confirm } from '@/ui/confirm'
import { formatDate, formatMoney, formatPercent, formatQty } from '@/ui/format'
import { toast } from '@/ui/toast'
import { ProductExpiryCard } from '../expiry/ProductExpiryCard'
import { AdjustStockModal } from '../inventory/AdjustStockModal'
import { productReportHref } from '../reports/productReportHref'
import { useDeleteProduct, useProduct, type ProductDetail } from './api'
import { describeUnit, unitNameKey } from './form'
import { useStickerLabel } from './labels/StickerLabelDialog'
import { formatStickerPrice } from './labels/stickerLabel'
import { NotFoundCard } from './NotFoundCard'
import { ProductThumb } from '../_shared/ProductThumb'
import styles from './ProductDetails.module.css'

/** `/products/:id`: everything about one product, with the actions the old details page had. */
export default function ProductDetailsPage() {
  const params = useParams()
  const id = Number(params.id)
  const validId = Number.isInteger(id) && id > 0
  const product = useProduct(validId ? id : null)

  if (!validId || product.error) return <NotFoundCard error={product.error} />
  if (product.isPending) return <Loader fullSection size="lg" />
  return <Details product={product.data} />
}

function Details({ product: p }: { product: ProductDetail }) {
  const { t } = useTranslation('products')
  // Basic has no suppliers: the supplier is left out.
  const pro = useIsPro()
  const navigate = useNavigate()
  const remove = useDeleteProduct()
  const label = useStickerLabel()
  const money = (amount: number) => formatMoney(amount, p.currencyNotation)
  const canEdit = useCan(Permissions.Products_Edit)
  const canSeeReports = useCan(Permissions.Reports_View)
  // Stock is adjusted right here (the Inventory page is part of Products now): Pro, with Inventory.Edit.
  const canAdjust = useCan(Permissions.Inventory_Edit) && pro
  const [adjusting, setAdjusting] = useState(false)

  const onDelete = async () => {
    const deleted = await confirm({
      title: t('DeleteProduct', { ns: 'common' }),
      message: t('AreYouSureYouWantToDeleteThisProduct'),
      detail: t('ThisActionCannotBeUndone', { ns: 'common' }),
      confirmLabel: t('Delete', { ns: 'common' }),
      danger: true,
      onConfirm: async () => {
        await remove.mutateAsync(p.id)
      },
    })
    if (!deleted) return
    toast.success(t('ProductDeletedSuccessfully', { ns: 'common' }))
    navigate('/products')
  }

  const stockTone = p.stockLevel === 'ok' ? 'success' : p.stockLevel === 'low' ? 'warning' : 'danger'
  // Weighed / measured products show stock and prices in their unit (12.5 kg, $4.00 / kg); counted ones in "units".
  const unit = describeUnit(p.unit)
  const unitKey = unitNameKey(unit.key)
  const unitName = unitKey ? t(unitKey, { ns: 'common' }) : (p.unit ?? '')
  const qty = (amount: number) =>
    unit.measured ? `${formatQty(amount)} ${unit.measured}` : t('details.units', { count: formatQty(amount) })
  const perUnit = unit.measured ? ` / ${unit.measured}` : ''
  const units = qty(p.stockQuantity)

  return (
    <div className={styles.page}>
      <PageHeader
        title={p.name}
        back={{ to: '/products', label: t('Prod_BackToProducts', { ns: 'common' }) }}
        primaryActionLabel={canEdit ? t('details.edit') : undefined}
        onPrimaryAction={canEdit ? () => navigate(`/products/${p.id}/edit`) : undefined}
      >
        <Button onClick={() => navigate(`/products/${p.id}/history`)}>{t('history.button')}</Button>
        {canSeeReports && <Button onClick={() => navigate(productReportHref(p.id))}>{t('Nav_ProductReport', { ns: 'common' })}</Button>}
        {p.barcode && (
          <Button onClick={() => void label.open({ name: p.name, code: p.barcode, price: formatStickerPrice(p.sellingPrice, p.currencyNotation) })}>
            {t('details.printLabel')}
          </Button>
        )}
      </PageHeader>

      <div className={styles.layout}>
        <section className={styles.card} aria-label={t('details.information')}>
          <h2 className={styles.cardTitle}>{t('details.information')}</h2>
          <dl className={styles.grid}>
            <Item label={t('picture.title')} wide>
              <ProductThumb name={p.name} imageUrl={p.imageUrl} categoryName={p.categoryName} size={88} />
            </Item>
            <Item label={t('Product Name', { ns: 'common' })}>{p.name}</Item>
            <Item label={t('Barcode', { ns: 'common' })}>
              <span dir="ltr" className="mono">
                {p.barcode || t('details.na')}
              </span>
            </Item>
            <Item label={t('Description', { ns: 'common' })} wide>
              {p.description || t('details.noDescription')}
            </Item>
            <Item label={t('Category', { ns: 'common' })}>
              <StatusBadge tone="info" label={p.categoryName ?? t('details.uncategorized')} />
            </Item>
            {pro && (
            <Item label={t('Supplier', { ns: 'common' })}>
              <StatusBadge tone="neutral" label={p.supplierName ?? t('details.noSupplier')} />
              {p.supplierDiscountRate > 0 && (
                <>
                  {' '}
                  <StatusBadge tone="warning" label={t('Prod_Discount', { 0: p.supplierDiscountRate, ns: 'common' })} />
                </>
              )}
            </Item>
            )}
            <Item label={t('Unit', { ns: 'common' })}>
              <StatusBadge tone={unit.family === 'count' ? 'neutral' : 'info'} label={unitName} />{' '}
              <span className={styles.hint}>{t(`details.soldBy.${unit.family}`)}</span>
            </Item>
            <Item label={t('Status')}>
              <StatusBadge tone={p.isActive ? 'success' : 'danger'} label={p.isActive ? t('Active') : t('Inactive')} />
            </Item>
            {p.isPack && (
              <Item label={t('Prod_IsPack', { ns: 'common' })} wide>
                {t('form.packReadOnly', { size: p.packSize ?? 0, name: p.singleProductName ?? '' })}
                <div className={styles.hint}>{t('form.packStockHint')}</div>
              </Item>
            )}
          </dl>

          <hr className={styles.rule} />
          <dl className={styles.grid3}>
            <Item label={t('Purchase Price', { ns: 'common' })}>
              <strong className="tabular-nums">{money(p.purchasePrice)}</strong>
              {perUnit && <span className={styles.hint}>{perUnit}</span>}
            </Item>
            <Item label={t('Selling Price', { ns: 'common' })}>
              <strong className={`${styles.good} tabular-nums`}>{money(p.sellingPrice)}</strong>
              {perUnit && <span className={styles.hint}>{perUnit}</span>}
            </Item>
            <Item label={t('details.profitMargin')}>
              <strong className="tabular-nums">{money(p.profitMargin)}</strong>
            </Item>
          </dl>

          {p.priceTiers.length > 0 && (
            <>
              <hr className={styles.rule} />
              <h3 className={styles.subTitle}>{t('Extra prices', { ns: 'common' })}</h3>
              <ul className={styles.tiers}>
                {p.priceTiers.map((tier) => (
                  <li key={tier.name ?? ""}>
                    <span>{tier.name ?? ""}</span>
                    <strong className="tabular-nums">{money(tier.price ?? 0)}</strong>
                  </li>
                ))}
              </ul>
            </>
          )}

          <hr className={styles.rule} />
          <dl className={styles.grid}>
            <Item label={t('Stock')}>
              <StatusBadge tone={stockTone} filled label={p.stockLevel === 'low' ? `${units} · ${t('LowStock')}` : p.stockLevel === 'out' ? `${units} · ${t('OutOfStock')}` : units} />
            </Item>
            <Item label={t('Minimum Stock Level', { ns: 'common' })}>{qty(p.minStockLevel)}</Item>
          </dl>
        </section>

        <div className={styles.side}>
          <section className={styles.card} aria-label={t('details.statistics')}>
            <h2 className={styles.cardTitle}>{t('details.statistics')}</h2>
            <dl className={styles.stats}>
              <Item label={t('details.stockValue')}>
                <strong className="tabular-nums">{money(p.stockValue)}</strong>
              </Item>
              <Item label={t('details.profitPercent')}>
                <strong className="tabular-nums">{formatPercent(p.profitMarginPercent, 2)}</strong>
              </Item>
              <Item label={t('Created', { ns: 'common' })}>{formatDate(p.createdAt)}</Item>
              {p.updatedAt && <Item label={t('details.lastUpdated')}>{formatDate(p.updatedAt)}</Item>}
            </dl>
          </section>

          {/* A pack's units, and so their dates, are on its single product. */}
          {!p.isPack && <ProductExpiryCard productId={p.id} cardClassName={styles.card} titleClassName={styles.cardTitle} />}

          <section className={styles.card} aria-label={t('QuickActions', { ns: 'common' })}>
            <h2 className={styles.cardTitle}>{t('QuickActions', { ns: 'common' })}</h2>
            <div className={styles.actions}>
              <Can permission={Permissions.Products_Edit}>
                <Button block onClick={() => navigate(`/products/${p.id}/edit`)}>
                  {t('details.edit')}
                </Button>
              </Can>
              <Can permission={Permissions.Products_Delete}>
                <Button variant="danger" block onClick={() => void onDelete()}>
                  {t('details.delete')}
                </Button>
              </Can>
              {canAdjust && (
                <Button block onClick={() => setAdjusting(true)}>
                  {t('AdjustStock', { ns: 'inventory' })}
                </Button>
              )}
            </div>
          </section>
        </div>
      </div>
      {label.dialog}
      {adjusting && (
        <AdjustStockModal product={{ id: p.id, name: p.name, currentStock: p.stockQuantity, unit: p.unit ?? null }} onClose={() => setAdjusting(false)} />
      )}
    </div>
  )
}

function Item({ label, children, wide }: { label: string; children: React.ReactNode; wide?: boolean }) {
  return (
    <div className={styles.item} data-wide={wide || undefined}>
      <dt className={styles.itemLabel}>{label}</dt>
      <dd className={styles.itemValue}>{children}</dd>
    </div>
  )
}
