import { Navigate, useSearchParams, type RouteObject } from 'react-router-dom'
import { Permissions } from '@/api/permissions'
import { loadNamespaces } from '@/core/i18n'
import { RequirePermission } from '@/core/permissions/permissions'
import { RequirePlan } from '@/shell/pages/pages'

async function loadInventoryStrings() {
  await loadNamespaces('inventory', 'print', 'products')
  return null
}

/**
 * The Inventory page is now part of the Products page: old links, bookmarks and the Razor redirect land there. The old
 * `?filter=lowstock` link opens the list filtered to low stock.
 */
function InventoryRedirect() {
  const [search] = useSearchParams()
  return <Navigate to={search.get('filter') === 'lowstock' ? '/products?stock=low' : '/products'} replace />
}

/** `/app/inventory/low-stock`, `/app/inventory/stock-value` (track C3): the two stock reports, opened from the Products page. */
const pages: RouteObject[] = [
  {
    path: 'inventory/low-stock',
    loader: loadInventoryStrings,
    lazy: async () => ({ Component: (await import('./LowStockPage')).default }),
  },
  {
    path: 'inventory/stock-value',
    loader: loadInventoryStrings,
    lazy: async () => ({ Component: (await import('./StockValuePage')).default }),
  },
]

/**
 * A Pro page: on Basic every route of the module shows the upgrade screen instead (the API refuses its calls too). Permission is
 * checked first, so someone who could never use the page sees Forbidden, not an invitation to upgrade.
 */
const routes: RouteObject[] = [
  // Outside the guards: someone who may see products but not stock still lands on the products list.
  { path: 'inventory', element: <InventoryRedirect /> },
  {
    element: <RequirePermission permission={Permissions.Inventory_View} />,
    children: [{ element: <RequirePlan feature="Inventory" />, children: pages }],
  },
]

export default routes
