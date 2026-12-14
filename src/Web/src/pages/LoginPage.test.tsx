import '@testing-library/jest-dom/vitest'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter, Route, Routes } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { AuthProvider } from '@/components/AuthProvider'
import i18n from '@/i18n'
import { api, ApiError } from '@/lib/api'
import { LoginPage } from './LoginPage'

function renderLogin() {
  const queryClient = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  })

  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter initialEntries={['/login']}>
        <AuthProvider>
          <Routes>
            <Route path="/login" element={<LoginPage />} />
            <Route path="/" element={<h1>Beranda Dashboard</h1>} />
            <Route path="/setup-2fa" element={<h1>Setup 2FA Page</h1>} />
          </Routes>
        </AuthProvider>
      </MemoryRouter>
    </QueryClientProvider>,
  )
}

describe('LoginPage', () => {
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

  it('validates required username and password before calling API', async () => {
    const loginSpy = vi.spyOn(api, 'login')
    renderLogin()

    fireEvent.click(await screen.findByRole('button', { name: /masuk/i }))

    expect(await screen.findByText(/username wajib diisi/i)).toBeInTheDocument()
    expect(await screen.findByText(/password wajib diisi/i)).toBeInTheDocument()
    expect(loginSpy).not.toHaveBeenCalled()
  })

  it('shows generic error on invalid credentials and lockout message on 423', async () => {
    const loginSpy = vi
      .spyOn(api, 'login')
      .mockRejectedValueOnce(
        new ApiError(401, 'invalid_credentials', 'Login failed', 'Username atau password salah.'),
      )
      .mockRejectedValueOnce(
        new ApiError(423, 'account_locked', 'Account locked', 'Akun terkunci.', 900),
      )

    renderLogin()

    fireEvent.change(await screen.findByLabelText(/username/i), { target: { value: 'operator1' } })
    fireEvent.change(screen.getByLabelText(/password/i), { target: { value: 'SalahPass123' } })
    fireEvent.click(screen.getByRole('button', { name: /masuk/i }))

    expect(await screen.findByRole('alert')).toHaveTextContent(/username atau password salah/i)

    fireEvent.click(screen.getByRole('button', { name: /masuk/i }))
    expect(await screen.findByRole('alert')).toHaveTextContent(/terkunci/i)
    expect(loginSpy).toHaveBeenCalledTimes(2)
  })

  it('transitions to 2FA verification step when server requests TOTP code', async () => {
    const loginSpy = vi
      .spyOn(api, 'login')
      .mockResolvedValueOnce({
        authenticated: false,
        requiresTwoFactor: true,
        requiresTwoFactorSetup: false,
        user: null,
      })
      .mockResolvedValueOnce({
        authenticated: true,
        requiresTwoFactor: false,
        requiresTwoFactorSetup: false,
        user: {
          id: '01900000-0000-7000-8000-000000000001',
          username: 'owner',
          role: 'Owner',
          isActive: true,
          twoFactorEnabled: true,
          requiresTwoFactorSetup: false,
          createdAt: '2026-12-14T14:00:00Z',
        },
      })

    renderLogin()

    fireEvent.change(await screen.findByLabelText(/username/i), { target: { value: 'owner' } })
    fireEvent.change(screen.getByLabelText(/password/i), { target: { value: 'OwnerPass!123' } })
    fireEvent.click(screen.getByRole('button', { name: /masuk/i }))

    const totpInput = await screen.findByLabelText(/kode 2fa/i)
    expect(totpInput).toBeInTheDocument()

    fireEvent.change(totpInput, { target: { value: '123456' } })
    fireEvent.click(screen.getByRole('button', { name: /verifikasi/i }))

    await waitFor(() => {
      expect(loginSpy).toHaveBeenLastCalledWith({
        username: 'owner',
        password: 'OwnerPass!123',
        totpCode: '123456',
      })
    })
  })
})
