import '@testing-library/jest-dom/vitest'
import { cleanup, fireEvent, render, screen } from '@testing-library/react'
import { afterEach, expect, it } from 'vitest'
import App from './App'
import i18n from './i18n'

afterEach(async () => {
  cleanup()
  await i18n.changeLanguage('id')
})

it('renders the greeting in Indonesian by default', () => {
  render(<App />)

  expect(screen.getByRole('heading', { name: 'Halo' })).toBeInTheDocument()
  expect(document.documentElement).toHaveAttribute('lang', 'id')
})

it('renders the English greeting when the language changes', async () => {
  render(<App />)

  fireEvent.change(screen.getByRole('combobox', { name: 'Bahasa' }), {
    target: { value: 'en' },
  })

  expect(
    await screen.findByRole('heading', { name: 'Hello' }),
  ).toBeInTheDocument()
  expect(document.documentElement).toHaveAttribute('lang', 'en')
})
