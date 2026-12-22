import { useEffect } from 'react'
import { isApiError } from '@/api/http'
import { toast } from '@/ui/toast'
import { MinimumStockModal } from '../inventory/MinimumStockModal'
import { useProduct, type ProductListItem } from './api'

/**
 * "Set minimum stock" from a products-list row. The list row does not carry the minimum, so the product is loaded first; the dialog
 * opens once it is known (the products cache usually has it already). If it cannot be loaded, the error shows and nothing opens.
 */
export function ProductMinimumStock({ product, onClose }: { product: ProductListItem; onClose: () => void }) {
  const detail = useProduct(product.id)
  const failed = detail.isError

  useEffect(() => {
    if (!failed) return
    toast.error(isApiError(detail.error) ? detail.error.message : String(detail.error))
    onClose()
  }, [failed, detail.error, onClose])

  if (!detail.data) return null
  return (
    <MinimumStockModal
      product={{ id: product.id, name: product.name, unit: product.unit, minimumStock: detail.data.minStockLevel }}
      onClose={onClose}
    />
  )
}
