/** The receipt styles in the order they are shown. The server draws them (Core/Printing/ReceiptStyles.cs): keep the two lists the same. */
export const RECEIPT_STYLES = ['classic', 'modern', 'bold', 'elegant', 'compact', 'table'] as const
export type ReceiptStyle = (typeof RECEIPT_STYLES)[number]
