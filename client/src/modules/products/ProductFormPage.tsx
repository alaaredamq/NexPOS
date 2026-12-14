import { useMemo, useState } from 'react'
import { FormProvider, useForm, useWatch } from 'react-hook-form'
import { useTranslation } from 'react-i18next'
import { Link, useNavigate, useParams, useSearchParams } from 'react-router-dom'
import { isApiError } from '@/api/http'
import { useIsPro } from '@/core/license/license'
import { Button } from '@/ui/Button'
import { IconButton } from '@/ui/IconButton'
import { Loader } from '@/ui/Loader'
import { Modal } from '@/ui/Modal'
import { PageHeader } from '@/ui/PageHeader'
import { formatMoney, formatQty, ltrIsolate } from '@/ui/format'
import { FormError } from '@/ui/form/FormError'
import { MoneyField } from '@/ui/form/MoneyField'
import { NumberField } from '@/ui/form/NumberField'
import { SelectField } from '@/ui/form/SelectField'
import { SwitchField } from '@/ui/form/SwitchField'
import { TextField } from '@/ui/form/TextField'
import { applyServerErrors } from '@/ui/form/serverErrors'
import { toast } from '@/ui/toast'
import { useObjectUrl } from '@/ui/hooks/useObjectUrl'
import { productsApi, useInvalidateProducts, useProduct, useProductLookups, useSaveProduct, type ProductDetail, type ProductLookups } from './api'
import {
  UNITS,
  describeUnit,
  unitNameKey,
  emptyProductForm,
  formFromProduct,
  productFormSchema,
  toSaveRequest,
  zodResolver,
  type ProductFormMessages,
  type ProductFormValues,
} from './form'
import { useStickerLabel } from './labels/StickerLabelDialog'
import { formatStickerPrice } from './labels/stickerLabel'
import { NotFoundCard } from './NotFoundCard'
import { PictureField } from './PictureField'
import { RemoveBackgroundDialog } from './RemoveBackgroundDialog'
import { PictureError, shrinkPicture } from './picture'
import { PriceTiersEditor } from './PriceTiersEditor'
import { vatLabel, vatOptions } from '../_shared/vat'
import styles from './ProductForm.module.css'

/** A picture chosen in the form but not saved yet: a new one (already shrunk), its removal, or no change. */
type PictureChange =
  | { kind: 'keep' }
  /** `original` is the file as chosen (background removal works on it at full detail); `cutout` once its background was removed. */
  | { kind: 'set'; blob: Blob; original?: Blob; cutout?: boolean }
  | { kind: 'remove' }

/** `/products/new` and `/products/:id/edit`: the same form, loaded with the lookups (and the product when editing). */
export default function ProductFormPage() {
  const params = useParams()
  const id = params.id === undefined ? null : Number(params.id)
  const validId = id === null || (Number.isInteger(id) && id > 0)
  const lookups = useProductLookups()
  const product = useProduct(validId ? id : null)

  if (!validId || product.error) return <NotFoundCard error={product.error} />
  if (lookups.isPending || (id !== null && product.isPending)) return <Loader fullSection size="lg" />
  if (lookups.error) return <NotFoundCard error={lookups.error} />

  return <ProductForm key={id ?? 'new'} lookups={lookups.data} product={product.data} />
}

/** The form shown over another page (see NewProductScreen) instead of as its own route. */
export interface EmbeddedProductForm {
  /** Starts the new product with this supplier chosen. */
  supplierId?: number | null
  onCreated: (product: ProductDetail) => void
  onCancel: () => void
}

export function ProductForm({ lookups, product, embedded }: { lookups: ProductLookups; product: ProductDetail | undefined; embedded?: EmbeddedProductForm }) {
  const { t } = useTranslation('products')
  // Basic has no suppliers: the supplier stays the default one (a product must have one) and its field is left out.
  const pro = useIsPro()
  const navigate = useNavigate()
  const editing = product !== undefined
  const save = useSaveProduct(product?.id ?? null)
  const label = useStickerLabel()
  // `?supplier=ID` (an old link) or the opener's supplier starts a new product with that supplier chosen.
  const [search] = useSearchParams()
  const presetSupplier = embedded ? Number(embedded.supplierId) : Number(search.get('supplier'))
  // A pack's single product can be created on the spot, full screen, and is then picked here.
  const [creatingSingle, setCreatingSingle] = useState(false)
  const [singleLabel, setSingleLabel] = useState<string | undefined>(undefined)
  const [formErrors, setFormErrors] = useState<string[]>([])
  const [generating, setGenerating] = useState(false)
  // The picture is applied with the rest of the form on Save (a new product has no id to attach it to before that).
  const [picture, setPicture] = useState<PictureChange>({ kind: 'keep' })
  const [shrinking, setShrinking] = useState(false)
  const [cutoutSource, setCutoutSource] = useState<Blob | null>(null)
  const invalidateProducts = useInvalidateProducts()
  const chosenUrl = useObjectUrl(picture.kind === 'set' ? picture.blob : null)
  const pictureUrl = picture.kind === 'set' ? chosenUrl : picture.kind === 'remove' ? null : (product?.imageUrl ?? null)

  const messages = useMemo<ProductFormMessages>(
    () => ({
      nameRequired: t('Prod_NameRequired', { ns: 'common' }),
      nameLength: t('Prod_NameLength', { ns: 'common' }),
      barcodeRequired: t('Barcode is required', { ns: 'common' }),
      categoryRequired: t('Category is required', { ns: 'common' }),
      supplierRequired: t('Supplier is required', { ns: 'common' }),
      purchasePrice: t('Purchase price must be greater than 0', { ns: 'common' }),
      sellingPrice: t('Selling price must be greater than 0', { ns: 'common' }),
      sellingAboveCost: t('Prod_PriceWarn', { ns: 'common' }),
      packSize: t('Pack size must be greater than 0', { ns: 'common' }),
      singleProduct: t('Prod_PackSingleRequired', { ns: 'common' }),
      tierName: t('Price name required', { ns: 'common' }),
      tierAmount: t('Price amount required', { ns: 'common' }),
      tierBelowCost: t('Price below purchase', { ns: 'common' }),
    }),
    [t],
  )

  const form = useForm<ProductFormValues>({
    resolver: zodResolver(productFormSchema(messages, editing ? 'edit' : 'create')),
    defaultValues: editing
      ? formFromProduct(product)
      : {
          ...emptyProductForm(lookups),
          ...(lookups.suppliers.some((s) => s.id === presetSupplier) ? { supplierId: presetSupplier } : {}),
        },
  })
  const { control, handleSubmit, setValue, getValues, clearErrors } = form
  const [currencyId, purchase, selling, isPack, categoryId, name, stock, minStock, unit] = useWatch({
    control,
    name: ['currencyId', 'purchasePrice', 'sellingPrice', 'isPack', 'categoryId', 'name', 'stockQuantity', 'minStockLevel', 'unit'],
  })
  const notation = lookups.currencies.find((c) => c.id === currencyId)?.notation ?? ''
  const profit = (selling ?? 0) - (purchase ?? 0)

  const categoryOptions = useMemo(() => lookups.categories.map((c) => ({ value: c.id, label: c.name })), [lookups.categories])
  const supplierOptions = useMemo(
    () =>
      lookups.suppliers.map((s) => ({
        value: s.id,
        label: s.discountRate > 0 ? `${s.name} (${t('Prod_Discount', { 0: s.discountRate, ns: 'common' })})` : s.name,
      })),
    [lookups.suppliers, t],
  )
  const currencyOptions = useMemo(() => lookups.currencies.map((c) => ({ value: c.id, label: ltrIsolate(`${c.code} (${c.notation})`) })), [lookups.currencies])
  const ownUnit = product?.unit ?? null
  const unitOptions = useMemo(() => {
    // A product saved with a unit that is no longer offered (box, pound) keeps it until someone picks another.
    const units: string[] = ownUnit && !(UNITS as readonly string[]).includes(ownUnit) ? [...UNITS, ownUnit] : [...UNITS]
    return units.map((u) => {
      const key = unitNameKey(u)
      return { value: u, label: key ? t(key, { ns: 'common' }) : u }
    })
  }, [t, ownUnit])
  const measured = describeUnit(unit)
  const perUnit = measured.measured ? t('form.pricePerUnit', { unit: measured.measured }) : undefined
  const sharesStock = editing ? product.isPack : isPack
  // Left empty, the product follows its category's VAT: the placeholder says which one that is.
  const categoryVat = lookups.categories.find((c) => c.id === categoryId)?.vatTreatment
  const vatPlaceholder = categoryVat ? t('Vat_SameAsCategoryIs', { ns: 'common', value: vatLabel(t, categoryVat) }) : t('Vat_SameAsCategory', { ns: 'common' })

  const pickPicture = async (file: File) => {
    setShrinking(true)
    try {
      const blob = await shrinkPicture(file)
      setPicture({ kind: 'set', blob, original: file })
    } catch (error) {
      const problem = error instanceof PictureError ? error.problem : 'unreadable'
      toast.error(t(`picture.error.${problem}`))
    } finally {
      setShrinking(false)
    }
  }

  /** Opens background removal on the best copy at hand: the file as chosen, else the saved picture. */
  const openCutout = async () => {
    if (picture.kind === 'set') return setCutoutSource(picture.original ?? picture.blob)
    if (!pictureUrl) return
    try {
      const response = await fetch(pictureUrl, { credentials: 'same-origin' })
      if (!response.ok) throw new Error(String(response.status))
      setCutoutSource(await response.blob())
    } catch {
      toast.error(t('cutout.failed'))
    }
  }

  /** Applies the picture change once the product exists. A failure here leaves the product saved and says so. */
  const savePicture = async (productId: number) => {
    if (picture.kind === 'keep') return
    try {
      if (picture.kind === 'set') await productsApi.setImage(productId, picture.blob)
      else if (product?.imageUrl) await productsApi.removeImage(productId)
      await invalidateProducts()
    } catch (error) {
      toast.error(t('picture.error.save', { detail: isApiError(error) ? error.message : '' }))
    }
  }

  const onSubmit = handleSubmit(async (values) => {
    setFormErrors([])
    try {
      const saved = await save.mutateAsync(toSaveRequest(values))
      await savePicture(saved.id)
      toast.success(editing ? t('form.updated') : t('form.created'))
      if (embedded) embedded.onCreated(saved)
      else navigate(editing ? `/products/${saved.id}` : '/products')
    } catch (error) {
      if (!isApiError(error)) throw error
      const unmatched = applyServerErrors(form, { errors: error.errors, detail: error.message, code: error.code })
      setFormErrors(unmatched.length > 0 || error.errors ? unmatched : [error.message])
    }
  })

  const generateBarcode = async () => {
    setGenerating(true)
    try {
      const { barcode } = await productsApi.generateBarcode()
      setValue('barcode', barcode, { shouldDirty: true })
      clearErrors('barcode')
    } catch {
      toast.error(t('Prod_GenFail', { ns: 'common' }))
    } finally {
      setGenerating(false)
    }
  }

  // Works before saving: the label is made from what is in the form right now.
  const printLabel = () =>
    void label.open({
      name: getValues('name'),
      code: getValues('barcode'),
      price: formatStickerPrice(getValues('sellingPrice') ?? 0, notation),
    })

  const loadSingleProducts = async (query: string) => {
    if (query.trim().length < 3) return []
    return (await productsApi.options(query.trim())).map((o) => ({ value: o.id, label: o.name, hint: o.barcode }))
  }

  return (
    <div className={styles.page}>
      <PageHeader
        title={editing ? t('form.editTitle') : t('Prod_CreateTitle', { ns: 'common' })}
        back={embedded ? undefined : { to: '/products', label: t('Prod_BackToProducts', { ns: 'common' }) }}
      >
        {embedded && <IconButton icon="close" label={t('Close', { ns: 'common' })} onClick={embedded.onCancel} />}
      </PageHeader>

      <FormProvider {...form}>
        <form className={styles.layout} onSubmit={onSubmit} noValidate>
          <div className={styles.card}>
            <h2 className={styles.cardTitle}>{t('Prod_Information', { ns: 'common' })}</h2>
            <FormError messages={formErrors} />

            <div className={styles.row}>
              <TextField<ProductFormValues> name="name" label={t('Product Name', { ns: 'common' })} placeholder={t('Prod_PhName', { ns: 'common' })} required maxLength={255} autoFocus />
              <div>
                <TextField<ProductFormValues> name="barcode" label={t('Barcode', { ns: 'common' })} placeholder={t('Prod_PhBarcode', { ns: 'common' })} required maxLength={50} dir="ltr" />
                <div className={styles.barcodeTools}>
                  <Button loading={generating} onClick={() => void generateBarcode()} title={t('Prod_GenerateTip', { ns: 'common' })}>
                    {t('Prod_Generate', { ns: 'common' })}
                  </Button>
                  <Button onClick={printLabel} title={t('Prod_PrintTip', { ns: 'common' })}>
                    {t('Prod_Print', { ns: 'common' })}
                  </Button>
                </div>
              </div>
            </div>

            <TextField<ProductFormValues> name="description" label={t('Description', { ns: 'common' })} placeholder={t('Prod_PhDescription', { ns: 'common' })} multiline rows={3} maxLength={1000} />

            <div className={styles.row}>
              <SelectField<ProductFormValues, number> name="categoryId" label={t('Category', { ns: 'common' })} options={categoryOptions} placeholder={t('Prod_PhCategory', { ns: 'common' })} required />
              {pro && <SelectField<ProductFormValues, number> name="supplierId" label={t('Supplier', { ns: 'common' })} options={supplierOptions} placeholder={t('Prod_PhSupplier', { ns: 'common' })} required />}
            </div>

            <SelectField<ProductFormValues, string> name="vatTreatment" label={t('Vat_Label', { ns: 'common' })} options={vatOptions(t)} placeholder={vatPlaceholder} clearable />

            <div className={styles.row4}>
              <MoneyField<ProductFormValues> name="purchasePrice" label={t('Purchase Price', { ns: 'common' })} currency={notation} placeholder="0.00" hint={perUnit} required />
              <MoneyField<ProductFormValues> name="sellingPrice" label={t('Selling Price', { ns: 'common' })} currency={notation} placeholder="0.00" hint={perUnit} required />
              <SelectField<ProductFormValues, number> name="currencyId" label={t('Currency', { ns: 'common' })} options={currencyOptions} placeholder={t('Prod_PhCurrency', { ns: 'common' })} />
              <SelectField<ProductFormValues, string> name="unit" label={t('Unit', { ns: 'common' })} options={unitOptions} placeholder={t('Prod_PhUnit', { ns: 'common' })} clearable />
            </div>

            <PriceTiersEditor currency={notation} />

            <div className={styles.row}>
              {sharesStock ? (
                <div>
                  <span className={styles.muted}>{t('Stock', { ns: 'common' })}</span>
                  {editing && <div>{formatQty(product.stockQuantity)}</div>}
                  <p className={styles.muted}>{t('form.packStockHint')}</p>
                </div>
              ) : (
                <NumberField<ProductFormValues> name="stockQuantity" label={editing ? t('Stock', { ns: 'common' }) : t('Initial Stock Quantity', { ns: 'common' })} min={0} placeholder="0" />
              )}
              <NumberField<ProductFormValues> name="minStockLevel" label={t('Minimum Stock Level', { ns: 'common' })} min={0} placeholder="0" />
            </div>

            <SwitchField<ProductFormValues> name="isActive" label={t('Prod_IsActive', { ns: 'common' })} />

            {editing ? (
              product.isPack && (
                <div className={styles.packBox}>
                  <div className={styles.row}>
                    <div>
                      <span className={styles.muted}>{t('Pack Size', { ns: 'common' })}</span>
                      <div>{product.packSize ?? 0}</div>
                    </div>
                    <div>
                      <span className={styles.muted}>{t('Single Product', { ns: 'common' })}</span>
                      <div>
                        {product.singleProductId ? (
                          <Link className={styles.link} to={`/products/${product.singleProductId}`}>
                            {product.singleProductName || `#${product.singleProductId}`}
                          </Link>
                        ) : (
                          '—'
                        )}
                      </div>
                    </div>
                  </div>
                  <p className={styles.muted}>{t('form.packReadOnlyHint')}</p>
                </div>
              )
            ) : (
              <>
                <SwitchField<ProductFormValues> name="isPack" label={t('Prod_IsPack', { ns: 'common' })} />
                {isPack && (
                  <div className={styles.packBox}>
                    <div className={styles.row}>
                      <NumberField<ProductFormValues> name="packSize" label={t('Pack Size', { ns: 'common' })} decimals={0} min={1} placeholder={t('Prod_PhPackSize', { ns: 'common' })} hint={t('Prod_PackSizeHelp', { ns: 'common' })} required />
                      <SelectField<ProductFormValues, number>
                        name="singleProductId"
                        label={t('Single Product', { ns: 'common' })}
                        loadOptions={loadSingleProducts}
                        placeholder={t('Prod_SearchPlaceholder', { ns: 'common' })}
                        hint={t('Prod_SingleProductHelp', { ns: 'common' })}
                        initialLabel={singleLabel}
                        required
                        clearable
                      />
                    </div>
                    {/* The single product may not exist yet: make it here, full screen, and it is picked when saved. Not inside itself. */}
                    {!embedded && (
                      <div>
                        <button type="button" className={styles.link} onClick={() => setCreatingSingle(true)}>
                          {t('Prod_AddProduct', { ns: 'common' })}
                        </button>
                        <p className={styles.muted}>{t('Prod_AddProductHelp', { ns: 'common' })}</p>
                      </div>
                    )}
                  </div>
                )}
              </>
            )}

            <div className={styles.actions}>
              <Button onClick={() => (embedded ? embedded.onCancel() : navigate(editing ? `/products/${product.id}` : '/products'))}>{t('Cancel', { ns: 'common' })}</Button>
              <Button type="submit" variant="primary" loading={save.isPending}>
                {editing ? t('form.save') : t('Prod_CreateButton', { ns: 'common' })}
              </Button>
            </div>
          </div>

          <aside className={styles.card} aria-label={t('Prod_Guidelines', { ns: 'common' })}>
            <h2 className={styles.cardTitle}>{t('picture.title')}</h2>
            <PictureField
              imageUrl={pictureUrl}
              busy={shrinking}
              onPick={(file) => void pickPicture(file)}
              onRemove={() => setPicture({ kind: 'remove' })}
              onRemoveBackground={picture.kind === 'set' && picture.cutout ? undefined : () => void openCutout()}
              preview={{
                name: name ?? '',
                price: selling ?? 0,
                notation,
                categoryName: lookups.categories.find((c) => c.id === categoryId)?.name ?? '',
                stock: stock ?? 0,
                minStock: minStock ?? 0,
                unit: unit ?? null,
                unitKind: measured.family,
              }}
            />
            <hr className={styles.rule} />
            <h2 className={styles.cardTitle}>{t('Prod_Guidelines', { ns: 'common' })}</h2>
            <ul className={styles.guidelines}>
              <li>{t('Prod_G1', { ns: 'common' })}</li>
              <li>{t('Prod_G2', { ns: 'common' })}</li>
              <li>{t('Prod_G3', { ns: 'common' })}</li>
              <li>{t('Prod_G4', { ns: 'common' })}</li>
              <li>{t('Prod_G5', { ns: 'common' })}</li>
            </ul>
            <hr className={styles.rule} />
            <h2 className={styles.cardTitle}>{t('Prod_ProfitPreview', { ns: 'common' })}</h2>
            <div className={styles.profit}>
              <div className={styles.profitRow}>
                <span>{t('Prod_PurchasePriceL', { ns: 'common' })}</span>
                <span className="tabular-nums">{formatMoney(purchase ?? 0, notation)}</span>
              </div>
              <div className={styles.profitRow}>
                <span>{t('Prod_SellingPriceL', { ns: 'common' })}</span>
                <span className="tabular-nums">{formatMoney(selling ?? 0, notation)}</span>
              </div>
              <div className={`${styles.profitRow} ${styles.profitTotal}`}>
                <span>{t('Prod_ProfitMargin', { ns: 'common' })}</span>
                <span className="tabular-nums" data-sign={profit > 0 ? 'positive' : profit < 0 ? 'negative' : undefined}>
                  {formatMoney(profit, notation)}
                </span>
              </div>
            </div>
          </aside>
        </form>
      </FormProvider>
      {label.dialog}
      {cutoutSource && (
        <RemoveBackgroundDialog
          source={cutoutSource}
          onClose={() => setCutoutSource(null)}
          onUse={(blob) => {
            setPicture({ kind: 'set', blob, cutout: true })
            setCutoutSource(null)
            toast.success(t('cutout.applied'))
          }}
        />
      )}
      {/* Outside the <form>: React passes events up through portals, and the new product's submit must not submit this one. */}
      {creatingSingle && (
        <NewProductScreen
          onClose={() => setCreatingSingle(false)}
          onCreated={(created) => {
            setSingleLabel(created.name)
            setValue('singleProductId', created.id, { shouldDirty: true })
            clearErrors('singleProductId')
            setCreatingSingle(false)
          }}
        />
      )}
    </div>
  )
}

/**
 * Product creation over the page that needs a new product (a pack's single product, a purchase), covering the whole window with no
 * side menu. It closes on Save or Cancel and hands the new product back, instead of opening a second window of the app.
 */
export function NewProductScreen({ supplierId, onCreated, onClose }: { supplierId?: number | null; onCreated: (product: ProductDetail) => void; onClose: () => void }) {
  const { t } = useTranslation('products')
  const lookups = useProductLookups()
  let body
  if (lookups.data) body = <ProductForm lookups={lookups.data} product={undefined} embedded={{ supplierId, onCreated, onCancel: onClose }} />
  else if (lookups.error) body = <NotFoundCard error={lookups.error} />
  else body = <Loader fullSection size="lg" />
  return (
    <Modal fullScreen onClose={onClose} aria-label={t('Prod_CreateTitle', { ns: 'common' })}>
      {body}
    </Modal>
  )
}
