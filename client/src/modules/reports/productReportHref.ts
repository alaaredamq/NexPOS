import type { Range } from './api'

/** The link the sales report and the product page use to open one product's report (optionally for a given period). */
export const productReportHref = (productId: number, range?: Range) =>
  `/reports/product?productId=${productId}${range ? `&from=${range.from}&to=${range.to}` : ''}`
