import type { RouteObject } from 'react-router-dom'
import { Permissions } from '@/api/permissions'
import { loadNamespaces } from '@/core/i18n'
import { RequirePermission } from '@/core/permissions/permissions'

/** `/app/reports` (track I1): one page for the old Reports index, the sales report and its daily / monthly / yearly variants. */
const routes: RouteObject[] = [
  {
    element: <RequirePermission permission={Permissions.Reports_View} />,
    children: [
      {
        path: 'reports',
        loader: () => loadNamespaces('reports', 'common').then(() => null),
        lazy: async () => ({ Component: (await import('./ReportsPage')).default }),
      },
      {
        // Profit and loss: every plan, any period.
        path: 'reports/profit-loss',
        loader: () => loadNamespaces('reports', 'common').then(() => null),
        lazy: async () => ({ Component: (await import('./ProfitLossPage')).default }),
      },
      {
        // The VAT return: every plan, any period.
        path: 'reports/vat',
        loader: () => loadNamespaces('reports', 'common').then(() => null),
        lazy: async () => ({ Component: (await import('./VatReportPage')).default }),
      },
      {
        // One product over a period: same period rules as the sales report.
        path: 'reports/product',
        loader: () => loadNamespaces('reports', 'common').then(() => null),
        lazy: async () => ({ Component: (await import('./ProductReportPage')).default }),
      },
    ],
  },
]

export default routes
