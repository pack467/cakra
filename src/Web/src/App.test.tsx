import '@testing-library/jest-dom/vitest'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, expect, it, vi } from 'vitest'
import { AppRoutes } from './AppRoutes'
import i18n from './i18n'
import { api } from './lib/api'

beforeEach(() => {
  vi.spyOn(api, 'getPublicInfo').mockResolvedValue({
    cafeName: 'Cakra Net',
    version: '1.0.0',
    setupRequired: false,
  })
  vi.spyOn(api, 'getMe').mockResolvedValue(null)
})

afterEach(async () => {
  cleanup()
  vi.restoreAllMocks()
  await i18n.changeLanguage('id')
})

it('renders the login screen in Indonesian by default and switches to English', async () => {
  const queryClient = new QueryClient({
    defaultOptions: { queries: { retry: false } },
  })

  render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter initialEntries={['/login']}>
        <AppRoutes />
      </MemoryRouter>
    </QueryClientProvider>,
  )

  expect(await screen.findByRole('heading', { name: /masuk ke dasbor/i })).toBeInTheDocument()
  expect(document.documentElement).toHaveAttribute('lang', 'id')

  fireEvent.change(screen.getByRole('combobox', { name: 'Bahasa' }), {
    target: { value: 'en' },
  })

  expect(await screen.findByRole('heading', { name: /sign in to dashboard/i })).toBeInTheDocument()
  expect(document.documentElement).toHaveAttribute('lang', 'en')
})
