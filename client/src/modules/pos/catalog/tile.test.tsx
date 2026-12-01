import { QueryClientProvider } from '@tanstack/react-query'
import { fireEvent, render, screen } from '@testing-library/react'
import { beforeAll, beforeEach, describe, expect, it } from 'vitest'
import '@/core/i18n'
import { loadNamespaces, setLanguage } from '@/core/i18n'
import { queryClient, queryKeys } from '@/api/queryClient'
import { makeSession } from '@/test/sessionFixture'
import type { PosProduct } from './api'
import { ProductTile } from './ProductTile'
import { monogram } from './tileLayout'

const soldOut = {
  id: 1,
  name: 'Cola',
  barcode: '0001',
  categoryName: 'Drinks',
  currencyNotation: '$',
  sellingPrice: 2,
  stockQuantity: 0,
  minimumStock: 5,
  unit: null,
  unitKind: 'count',
  isPack: false,
  packSize: null,
} as unknown as PosProduct

function showTile(plan: 'Basic' | 'Pro') {
  const session = makeSession()
  queryClient.setQueryData(queryKeys.session, { ...session, license: { ...session.license, plan } })
  render(
    <QueryClientProvider client={queryClient}>
      <ProductTile product={soldOut} onPress={() => {}} />
    </QueryClientProvider>,
  )
}

beforeAll(async () => {
  await loadNamespaces('pos', 'common')
})

beforeEach(async () => {
  queryClient.clear()
  await setLanguage('en')
})

describe('product key and the plan', () => {
  it.each(['Pro', 'Basic'] as const)('shows the stock (here: sold out) on %s', (plan) => {
    showTile(plan)
    const key = screen.getByRole('button', { name: /Cola/ })
    expect(key).toHaveTextContent(/out of stock/i)
    expect(key).toHaveTextContent('2.00')
    expect(key).toHaveAttribute('data-stock', 'out')
  })
})

describe('picture keys', () => {
  function showPictureTile(product: PosProduct) {
    render(
      <QueryClientProvider client={queryClient}>
        <ProductTile product={product} onPress={() => {}} layout="pictures" />
      </QueryClientProvider>,
    )
    return screen.getByRole('button', { name: new RegExp(product.name) })
  }

  it('shows the picture over the lettered tile and falls back to the letters when it cannot load', () => {
    const key = showPictureTile({ ...soldOut, stockQuantity: 20, name: 'Iced Latte', imageUrl: '/api/v1/products/1/image?v=1' } as PosProduct)
    const img = key.querySelector('img')!
    expect(img).toHaveAttribute('src', '/api/v1/products/1/image?v=1')
    expect(key).toHaveAttribute('data-layout', 'pictures')
    expect(key).toHaveTextContent('IL')

    fireEvent.error(img)
    expect(key.querySelector('img')).toBeNull()
    expect(key).toHaveTextContent('IL')
  })

  it('gives a product without a picture its initials, and the key keeps its name and price', () => {
    const key = showPictureTile({ ...soldOut, name: 'Cola' } as PosProduct)
    expect(key.querySelector('img')).toBeNull()
    expect(key).toHaveTextContent('C')
    expect(key).toHaveTextContent('2.00')
  })
})

describe('monogram', () => {
  it.each([
    ['Iced Latte', 'IL'],
    ['cola', 'C'],
    ['  (New) Chicken burger large', 'NC'],
    ['شاي أخضر', 'شأ'],
    ['7up', '7'],
  ])('%s → %s', (name, letters) => {
    expect(monogram(name)).toBe(letters)
  })
})
