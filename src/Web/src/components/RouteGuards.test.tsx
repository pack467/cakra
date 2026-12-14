import '@testing-library/jest-dom/vitest'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { AppRoutes } from '@/AppRoutes'
import i18n from '@/i18n'
import { api, type AuthUser, type PublicSystemInfo } from '@/lib/api'

function renderAt(
  initialPath: string,
  publicInfo: PublicSystemInfo,
  user: AuthUser | null,
) {
  vi.spyOn(api, 'getPublicInfo').mockResolvedValue(publicInfo)
  vi.spyOn(api, 'getMe').mockResolvedValue(user)
  vi.spyOn(api, 'listUsers').mockResolvedValue(user ? [user] : [])
  vi.spyOn(api, 'listDevices').mockResolvedValue([])
  vi.spyOn(api, 'listDeviceGroups').mockResolvedValue([])
  vi.spyOn(api, 'listSessions').mockResolvedValue([])
  vi.spyOn(api, 'listPairingTokens').mockResolvedValue([])
  vi.spyOn(api, 'listPricingProfiles').mockResolvedValue([])
  vi.spyOn(api, 'listPolicies').mockResolvedValue([])
  vi.spyOn(api, 'setupTwoFactor').mockResolvedValue({
    manualSecret: 'JBSWY3DPEHPK3PXP',
    otpAuthUri: 'otpauth://totp/Cakra:owner?secret=JBSWY3DPEHPK3PXP&issuer=Cakra',
    issuer: 'Cakra',
    accountName: 'owner',
  })

  const queryClient = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  })

  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter initialEntries={[initialPath]}>
        <AppRoutes />
      </MemoryRouter>
    </QueryClientProvider>,
  )
}

const readyInfo: PublicSystemInfo = {
  cafeName: 'Cakra Net',
  version: '1.0.0',
  setupRequired: false,
}

describe('Route guards and role-based UI', () => {
  afterEach(async () => {
    cleanup()
    vi.restoreAllMocks()
    await i18n.changeLanguage('id')
  })

  it('redirects to /setup when initial setup is required', async () => {
    renderAt('/', { cafeName: 'Cakra Net', version: '1.0.0', setupRequired: true }, null)

    expect(
      await screen.findByRole('heading', { name: /buat akun owner pertama/i }),
    ).toBeInTheDocument()
  })

  it('redirects unauthenticated users to /login', async () => {
    renderAt('/', readyInfo, null)

    expect(await screen.findByRole('heading', { name: /masuk ke dasbor/i })).toBeInTheDocument()
  })

  it('redirects Owner without active 2FA to /setup-2fa', async () => {
    renderAt('/', readyInfo, {
      id: '01900000-0000-7000-8000-000000000001',
      username: 'owner1',
      role: 'Owner',
      isActive: true,
      twoFactorEnabled: false,
      requiresTwoFactorSetup: true,
      createdAt: '2026-12-14T14:00:00Z',
    })

    expect(await screen.findByRole('heading', { name: /aktifkan autentikasi 2fa/i })).toBeInTheDocument()
  })

  it('hides Users nav for Operator and redirects /users to 403 Forbidden page', async () => {
    const operatorUser: AuthUser = {
      id: '01900000-0000-7000-8000-000000000002',
      username: 'kasir1',
      role: 'Operator',
      isActive: true,
      twoFactorEnabled: false,
      requiresTwoFactorSetup: false,
      createdAt: '2026-12-14T14:00:00Z',
    }

    renderAt('/', readyInfo, operatorUser)

    expect(await screen.findByRole('heading', { name: /monitor pc realtime/i })).toBeInTheDocument()
    expect(screen.queryByRole('link', { name: /pengguna/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: /^pc$/i })).not.toBeInTheDocument()
    expect(screen.queryByRole('link', { name: /grup pc/i })).not.toBeInTheDocument()

    cleanup()
    renderAt('/users', readyInfo, operatorUser)
    expect(await screen.findByRole('heading', { name: /403/i })).toBeInTheDocument()

    cleanup()
    renderAt('/devices', readyInfo, operatorUser)
    expect(await screen.findByRole('heading', { name: /403/i })).toBeInTheDocument()

    cleanup()
    renderAt('/device-groups', readyInfo, operatorUser)
    expect(await screen.findByRole('heading', { name: /403/i })).toBeInTheDocument()
  })

  it('shows Users, PC, and Device Groups nav for Admin and allows opening /devices and /device-groups', async () => {
    const adminUser: AuthUser = {
      id: '01900000-0000-7000-8000-000000000003',
      username: 'admin1',
      role: 'Admin',
      isActive: true,
      twoFactorEnabled: false,
      requiresTwoFactorSetup: false,
      createdAt: '2026-12-14T14:00:00Z',
    }

    renderAt('/users', readyInfo, adminUser)

    expect(await screen.findByRole('heading', { name: /manajemen pengguna/i })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /pengguna/i })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /^pc$/i })).toBeInTheDocument()
    expect(screen.getByRole('link', { name: /grup pc/i })).toBeInTheDocument()

    const roleSelect = screen.getByLabelText(/peran/i)
    expect(roleSelect).toHaveTextContent('Operator')
    expect(roleSelect).toHaveTextContent('Admin')
    expect(roleSelect).not.toHaveTextContent('Owner')

    cleanup()
    renderAt('/devices', readyInfo, adminUser)
    expect(await screen.findByRole('heading', { name: /manajemen pc/i })).toBeInTheDocument()

    cleanup()
    renderAt('/device-groups', readyInfo, adminUser)
    expect(await screen.findByRole('heading', { level: 1, name: /^grup pc$/i })).toBeInTheDocument()
  })

  it('allows Owner with active 2FA to see all roles including Owner and disables last-Owner deactivation', async () => {
    const ownerUser: AuthUser = {
      id: '01900000-0000-7000-8000-000000000004',
      username: 'owner1',
      role: 'Owner',
      isActive: true,
      twoFactorEnabled: true,
      requiresTwoFactorSetup: false,
      createdAt: '2026-12-14T14:00:00Z',
    }

    renderAt('/users', readyInfo, ownerUser)

    expect(await screen.findByRole('heading', { name: /manajemen pengguna/i })).toBeInTheDocument()
    const roleSelect = screen.getByLabelText(/peran/i)
    expect(roleSelect).toHaveTextContent('Operator')
    expect(roleSelect).toHaveTextContent('Admin')
    expect(roleSelect).toHaveTextContent('Owner')

    // Last active Owner cannot be deactivated from UI.
    expect(screen.queryByRole('button', { name: /nonaktifkan/i })).not.toBeInTheDocument()
  })
})
