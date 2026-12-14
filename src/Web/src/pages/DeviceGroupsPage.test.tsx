import '@testing-library/jest-dom/vitest'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { cleanup, fireEvent, render, screen, waitFor } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import i18n from '@/i18n'
import { api, type DeviceGroupItem } from '@/lib/api'
import { DeviceGroupsPage } from './DeviceGroupsPage'

const sampleGroups: DeviceGroupItem[] = [
  {
    id: '01900000-0000-7000-8000-000000000003',
    name: 'Reguler',
    pcClass: 'Regular',
    pricingProfileId: '01900000-0000-7000-8000-000000000002',
    pricingProfileName: 'Default',
    policyId: null,
    policyName: null,
    deviceCount: 2,
  },
]

function renderGroupsPage() {
  const queryClient = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  })

  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter>
        <DeviceGroupsPage />
      </MemoryRouter>
    </QueryClientProvider>,
  )
}

describe('DeviceGroupsPage', () => {
  beforeEach(() => {
    vi.spyOn(api, 'listDeviceGroups').mockResolvedValue(sampleGroups)
    vi.spyOn(api, 'listPricingProfiles').mockResolvedValue([
      { id: '01900000-0000-7000-8000-000000000002', name: 'Default' },
    ])
    vi.spyOn(api, 'listPolicies').mockResolvedValue([])
  })

  afterEach(async () => {
    cleanup()
    vi.restoreAllMocks()
    await i18n.changeLanguage('id')
  })

  it('validates group name, creates a new group, and edits an existing group', async () => {
    const createSpy = vi.spyOn(api, 'createDeviceGroup').mockResolvedValue({
      id: '01900000-0000-7000-8000-000000000010',
      name: 'VIP Room',
      pcClass: 'VIP',
      pricingProfileId: '01900000-0000-7000-8000-000000000002',
      pricingProfileName: 'Default',
      policyId: null,
      policyName: null,
      deviceCount: 0,
    })
    const updateSpy = vi.spyOn(api, 'updateDeviceGroup').mockResolvedValue({
      ...sampleGroups[0],
      name: 'Reguler Utama',
    })

    renderGroupsPage()

    expect(await screen.findByText('Reguler')).toBeInTheDocument()

    // Empty submit triggers validation without calling API
    fireEvent.click(screen.getByRole('button', { name: /tambah grup/i }))
    expect(await screen.findByText(/nama grup wajib diisi/i)).toBeInTheDocument()
    expect(createSpy).not.toHaveBeenCalled()

    // Create VIP group
    fireEvent.change(screen.getByLabelText(/nama grup/i), { target: { value: 'VIP Room' } })
    fireEvent.change(screen.getByLabelText(/kelas pc/i), { target: { value: 'VIP' } })
    fireEvent.change(screen.getByLabelText(/profil tarif/i), {
      target: { value: '01900000-0000-7000-8000-000000000002' },
    })
    fireEvent.click(screen.getByRole('button', { name: /tambah grup/i }))

    await waitFor(() => {
      expect(createSpy).toHaveBeenCalledWith({
        name: 'VIP Room',
        pcClass: 'VIP',
        pricingProfileId: '01900000-0000-7000-8000-000000000002',
        policyId: null,
      })
    })

    // Edit existing group
    fireEvent.click(screen.getByRole('button', { name: /ubah/i }))
    fireEvent.change(screen.getByLabelText(/nama grup/i), { target: { value: 'Reguler Utama' } })
    fireEvent.click(screen.getByRole('button', { name: /simpan perubahan/i }))

    await waitFor(() => {
      expect(updateSpy).toHaveBeenCalledWith(
        sampleGroups[0].id,
        expect.objectContaining({
          name: 'Reguler Utama',
          pcClass: 'Regular',
        }),
      )
    })
  })
})
