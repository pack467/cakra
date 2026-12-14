import '@testing-library/jest-dom/vitest'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import i18n from '@/i18n'
import { api, type DeviceGroupItem, type DeviceItem, type PairingTokenItem } from '@/lib/api'
import { DevicesPage } from './DevicesPage'

const sampleGroups: DeviceGroupItem[] = [
  {
    id: '01900000-0000-7000-8000-000000000003',
    name: 'Reguler',
    pcClass: 'Regular',
    pricingProfileId: '01900000-0000-7000-8000-000000000002',
    pricingProfileName: 'Default',
    policyId: null,
    policyName: null,
    deviceCount: 1,
  },
]

const sampleDevices: DeviceItem[] = [
  {
    id: '01900000-0000-7000-8000-000000000101',
    name: 'PC-01',
    hostname: 'DESKTOP-PC01',
    mac: 'AA:BB:CC:DD:EE:01',
    ip: '192.168.1.11',
    groupId: sampleGroups[0].id,
    groupName: 'Reguler',
    pcClass: 'Regular',
    status: 'Offline',
    clientVersion: '1.0.0',
    lastSeenAt: '2026-12-14T14:00:00Z',
    createdAt: '2026-12-14T14:00:00Z',
    revokedAt: null,
    isPaired: true,
    isRevoked: false,
  },
]

const sampleTokens: PairingTokenItem[] = [
  {
    id: '01900000-0000-7000-8000-000000000201',
    label: 'Batch Awal',
    maxUses: 5,
    usedCount: 1,
    defaultGroupId: sampleGroups[0].id,
    defaultGroupName: 'Reguler',
    createdBy: 'owner',
    createdAt: '2026-12-14T14:00:00Z',
    expiresAt: '2026-12-15T14:00:00Z',
    usedAt: '2026-12-14T14:05:00Z',
    revokedAt: null,
    status: 'Active',
  },
]

function renderDevicesPage() {
  const queryClient = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  })

  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter>
        <DevicesPage />
      </MemoryRouter>
    </QueryClientProvider>,
  )
}

describe('DevicesPage', () => {
  beforeEach(() => {
    vi.spyOn(api, 'listDevices').mockResolvedValue(sampleDevices)
    vi.spyOn(api, 'listDeviceGroups').mockResolvedValue(sampleGroups)
    vi.spyOn(api, 'listPairingTokens').mockResolvedValue(sampleTokens)
  })

  afterEach(async () => {
    cleanup()
    vi.restoreAllMocks()
    await i18n.changeLanguage('id')
  })

  it('renders devices table, generates pairing code with copyable msiexec command, and revokes device', async () => {
    const createTokenSpy = vi.spyOn(api, 'createPairingToken').mockResolvedValue({
      token: {
        ...sampleTokens[0],
        id: '01900000-0000-7000-8000-000000000202',
        label: 'PC VIP',
        maxUses: 3,
        usedCount: 0,
      },
      plaintextToken: 'K7M9P2QR',
    })
    const revokeDeviceSpy = vi.spyOn(api, 'revokeDevice').mockResolvedValue({
      ...sampleDevices[0],
      isPaired: false,
      isRevoked: true,
      revokedAt: '2026-12-14T15:00:00Z',
    })

    renderDevicesPage()

    expect(await screen.findByText('PC-01')).toBeInTheDocument()
    expect(screen.getByText('AA:BB:CC:DD:EE:01')).toBeInTheDocument()

    // Create pairing token
    fireEvent.change(screen.getByLabelText(/label token/i), { target: { value: 'PC VIP' } })
    fireEvent.change(screen.getByLabelText(/kuota pemakaian/i), { target: { value: '3' } })
    fireEvent.click(screen.getByRole('button', { name: /buat token pairing/i }))

    await waitFor(() => {
      expect(createTokenSpy).toHaveBeenCalledWith(
        expect.objectContaining({
          label: 'PC VIP',
          maxUses: 3,
          expiresInHours: 24,
        }),
      )
    })

    // Large code + ready-to-copy ClientSetup.msi command displayed
    expect(await screen.findByText('K7M9P2QR')).toBeInTheDocument()
    expect(
      screen.getByText(/ClientSetup\.msi \/qn SERVER=.*TOKEN=K7M9P2QR/),
    ).toBeInTheDocument()

    // Revoke device
    fireEvent.click(screen.getByRole('button', { name: /cabut akses/i }))
    await waitFor(() => {
      expect(revokeDeviceSpy).toHaveBeenCalledWith(sampleDevices[0].id)
    })
  })
})
