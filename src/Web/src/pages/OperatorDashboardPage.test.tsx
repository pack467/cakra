import '@testing-library/jest-dom/vitest'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { act, cleanup, fireEvent, render, screen, waitFor, within } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { AppRoutes } from '@/AppRoutes'
import i18n from '@/i18n'
import {
  api,
  ApiError,
  type AuthUser,
  type DeviceCommandDeliveryResult,
  type DeviceGroupItem,
  type DeviceItem,
  type MemberItem,
  type PublicSystemInfo,
  type SessionItem,
} from '@/lib/api'
import {
  setDashboardHubClientFactory,
  type DashboardHubHandlers,
} from '@/lib/dashboard-hub'
import { OperatorDashboardPage } from '@/pages/OperatorDashboardPage'
import { useOperatorStore } from '@/stores/operator-store'

const GROUP_REGULAR: DeviceGroupItem = {
  id: '01900000-0000-7000-8000-000000000010',
  name: 'Reguler',
  pcClass: 'Regular',
  pricingProfileId: '01900000-0000-7000-8000-000000000001',
  pricingProfileName: 'Default',
  policyId: null,
  policyName: null,
  deviceCount: 2,
}

const GROUP_VIP: DeviceGroupItem = {
  id: '01900000-0000-7000-8000-000000000020',
  name: 'VIP Room',
  pcClass: 'VIP',
  pricingProfileId: '01900000-0000-7000-8000-000000000001',
  pricingProfileName: 'Default',
  policyId: null,
  policyName: null,
  deviceCount: 2,
}

const GROUP_CONSOLE: DeviceGroupItem = {
  id: '01900000-0000-7000-8000-000000000030',
  name: 'PS5 Lounge',
  pcClass: 'Console',
  pricingProfileId: '01900000-0000-7000-8000-000000000001',
  pricingProfileName: 'Default',
  policyId: null,
  policyName: null,
  deviceCount: 1,
}

const PC_01: DeviceItem = {
  id: '01900000-0000-7000-8000-000000000101',
  name: 'PC-01',
  mac: 'AA:BB:CC:DD:EE:01',
  hostname: 'PC-01-HOST',
  ip: '192.168.1.101',
  groupId: GROUP_REGULAR.id,
  groupName: GROUP_REGULAR.name,
  pcClass: 'Regular',
  status: 'Locked',
  clientVersion: '1.0.0',
  lastSeenAt: '2026-12-15T05:00:00Z',
  isPaired: true,
  isRevoked: false,
  revokedAt: null,
  createdAt: '2026-12-15T01:00:00Z',
}

const PC_02: DeviceItem = {
  id: '01900000-0000-7000-8000-000000000102',
  name: 'PC-02',
  mac: 'AA:BB:CC:DD:EE:02',
  hostname: 'PC-02-HOST',
  ip: '192.168.1.102',
  groupId: GROUP_REGULAR.id,
  groupName: GROUP_REGULAR.name,
  pcClass: 'Regular',
  status: 'InUse',
  clientVersion: '1.0.0',
  lastSeenAt: '2026-12-15T05:00:00Z',
  isPaired: true,
  isRevoked: false,
  revokedAt: null,
  createdAt: '2026-12-15T01:00:00Z',
}

const PC_12: DeviceItem = {
  id: '01900000-0000-7000-8000-000000000112',
  name: 'PC-12',
  mac: 'AA:BB:CC:DD:EE:12',
  hostname: 'VIP-12-HOST',
  ip: '192.168.1.112',
  groupId: GROUP_VIP.id,
  groupName: GROUP_VIP.name,
  pcClass: 'VIP',
  status: 'Locked',
  clientVersion: '1.0.0',
  lastSeenAt: '2026-12-15T05:00:00Z',
  isPaired: true,
  isRevoked: false,
  revokedAt: null,
  createdAt: '2026-12-15T01:00:00Z',
}

const PC_CONSOLE: DeviceItem = {
  id: '01900000-0000-7000-8000-000000000130',
  name: 'PS5-01',
  mac: 'AA:BB:CC:DD:EE:30',
  hostname: 'PS5-01-HOST',
  ip: '192.168.1.130',
  groupId: GROUP_CONSOLE.id,
  groupName: GROUP_CONSOLE.name,
  pcClass: 'Console',
  status: 'Locked',
  clientVersion: '1.0.0',
  lastSeenAt: '2026-12-15T05:00:00Z',
  isPaired: true,
  isRevoked: false,
  revokedAt: null,
  createdAt: '2026-12-15T01:00:00Z',
}

const ACTIVE_SESSION_PC02: SessionItem = {
  id: '01900000-0000-7000-8000-000000000202',
  deviceId: PC_02.id,
  deviceName: PC_02.name,
  memberId: null,
  memberName: null,
  type: 'PrepaidGuest',
  status: 'Active',
  startedAtUtc: '2026-12-15T04:00:00Z',
  endedAtUtc: null,
  lastSeenAtUtc: '2026-12-15T05:00:00Z',
  prepaidCredit: 10000,
  charged: 0,
  estimatedTotal: 5000,
  remainingSeconds: 2400,
  walletBalance: null,
  endReason: null,
  postpaidStatus: 'NotApplicable',
  pricingAnomalyFlagged: false,
  version: 1,
  segments: [],
}

const SAMPLE_MEMBER: MemberItem = {
  id: '01900000-0000-7000-8000-000000000301',
  username: 'andi99',
  name: 'Andi Wijaya',
  phone: '08123456789',
  levelId: '01900000-0000-7000-8000-000000000401',
  levelName: 'Silver',
  discountPercent: 10,
  isActive: true,
  balance: 35000,
  createdAtUtc: '2026-12-01T00:00:00Z',
}

const OPERATOR_USER: AuthUser = {
  id: '01900000-0000-7000-8000-000000000002',
  username: 'kasir1',
  role: 'Operator',
  isActive: true,
  twoFactorEnabled: false,
  requiresTwoFactorSetup: false,
  createdAt: '2026-12-14T14:00:00Z',
}

const PUBLIC_INFO: PublicSystemInfo = {
  cafeName: 'Cakra Net',
  version: '1.0.0',
  setupRequired: false,
}

function makeCommandResult(
  deviceId: string,
  type: string,
): DeviceCommandDeliveryResult {
  return {
    commandId: '01900000-0000-7000-8000-000000009901',
    deviceId,
    type,
    status: 'Acked',
    attempts: 1,
    error: null,
    issuedAtUtc: '2026-12-15T05:00:00Z',
    ackedAtUtc: '2026-12-15T05:00:01Z',
    wasIdempotentReplay: false,
  }
}

function renderDashboardPage(
  devices: DeviceItem[] = [PC_01, PC_02, PC_12, PC_CONSOLE],
  groups: DeviceGroupItem[] = [GROUP_REGULAR, GROUP_VIP, GROUP_CONSOLE],
  sessions: SessionItem[] = [ACTIVE_SESSION_PC02],
) {
  vi.spyOn(api, 'listDevices').mockResolvedValue(devices)
  vi.spyOn(api, 'listDeviceGroups').mockResolvedValue(groups)
  vi.spyOn(api, 'listSessions').mockResolvedValue(sessions)
  vi.spyOn(api, 'listMembers').mockResolvedValue([SAMPLE_MEMBER])

  const queryClient = new QueryClient({
    defaultOptions: {
      queries: { retry: false },
      mutations: { retry: false },
    },
  })

  return render(
    <QueryClientProvider client={queryClient}>
      <MemoryRouter>
        <OperatorDashboardPage />
      </MemoryRouter>
    </QueryClientProvider>,
  )
}

describe('OperatorDashboardPage & realtime workflow', () => {
  afterEach(async () => {
    cleanup()
    vi.restoreAllMocks()
    setDashboardHubClientFactory(null)
    useOperatorStore.getState().resetTransientState()
    useOperatorStore.getState().setViewMode('grid')
    useOperatorStore.getState().setTouchMode(false)
    useOperatorStore.getState().setTheme('light')
    window.localStorage.clear()
    await i18n.changeLanguage('id')
  })

  it('filters by group and status, switches Grid/Table views, and toggles Touch Mode', async () => {
    renderDashboardPage()

    expect(await screen.findByTestId(`pc-card-${PC_01.id}`)).toBeInTheDocument()
    expect(screen.getByTestId(`pc-card-${PC_02.id}`)).toBeInTheDocument()
    expect(screen.getByTestId(`pc-card-${PC_12.id}`)).toBeInTheDocument()

    // Filter by VIP group
    fireEvent.click(screen.getByRole('button', { name: /vip room/i }))
    expect(screen.getByTestId(`pc-card-${PC_12.id}`)).toBeInTheDocument()
    expect(screen.queryByTestId(`pc-card-${PC_01.id}`)).not.toBeInTheDocument()

    // Reset group and filter by Dipakai status
    const statusFilterBar = screen.getByRole('group', { name: /monitor pc realtime/i })
    fireEvent.click(screen.getByRole('button', { name: /semua grup/i }))
    fireEvent.click(within(statusFilterBar).getByRole('button', { name: /dipakai/i }))
    expect(screen.getByTestId(`pc-card-${PC_02.id}`)).toBeInTheDocument()
    expect(screen.queryByTestId(`pc-card-${PC_01.id}`)).not.toBeInTheDocument()

    // Reset status filter
    fireEvent.click(within(statusFilterBar).getByRole('button', { name: /^semua/i }))
    expect(screen.getByTestId(`pc-card-${PC_01.id}`)).toBeInTheDocument()

    // Toggle Touch Mode
    const grid = screen.getByTestId('pc-card-grid')
    expect(grid).toHaveAttribute('data-touch-mode', 'false')
    fireEvent.click(screen.getByRole('button', { name: /mode sentuh/i }))
    expect(screen.getByTestId('pc-card-grid')).toHaveAttribute('data-touch-mode', 'true')

    // Switch to Table view
    fireEvent.click(screen.getByRole('button', { name: /tabel/i }))
    expect(screen.getByRole('table')).toBeInTheDocument()
    expect(screen.getByTestId(`pc-row-${PC_01.id}`)).toBeInTheDocument()
    expect(screen.getByTestId(`pc-row-${PC_02.id}`)).toBeInTheDocument()
  })

  it('starts PrepaidGuest, PostpaidGuest, and Member sessions and displays 422 Console tariff errors', async () => {
    const startSpy = vi
      .spyOn(api, 'startSession')
      .mockResolvedValue({ ...ACTIVE_SESSION_PC02, deviceId: PC_01.id })

    renderDashboardPage()

    // Open PC-01 Sheet -> Start PrepaidGuest with 10k preset
    fireEvent.click(await screen.findByTestId(`pc-card-${PC_01.id}`))
    const dialog = await screen.findByRole('dialog')
    fireEvent.click(within(dialog).getByRole('button', { name: '10k' }))
    fireEvent.click(within(dialog).getByRole('button', { name: /mulai sesi/i }))

    await waitFor(() => {
      expect(startSpy).toHaveBeenCalledWith({
        deviceId: PC_01.id,
        type: 'PrepaidGuest',
        prepaidAmount: 10000,
      })
    })

    // Switch to PostpaidGuest
    fireEvent.click(within(dialog).getByRole('tab', { name: /pascabayar/i }))
    fireEvent.click(within(dialog).getByRole('button', { name: /mulai sesi/i }))

    await waitFor(() => {
      expect(startSpy).toHaveBeenCalledWith({
        deviceId: PC_01.id,
        type: 'PostpaidGuest',
      })
    })

    // Switch to Member
    fireEvent.click(within(dialog).getByRole('tab', { name: /^member$/i }))
    const memberSelect = await within(dialog).findByLabelText(/pilih member aktif/i)
    fireEvent.change(memberSelect, { target: { value: SAMPLE_MEMBER.id } })
    fireEvent.click(within(dialog).getByRole('button', { name: /mulai sesi/i }))

    await waitFor(() => {
      expect(startSpy).toHaveBeenCalledWith({
        deviceId: PC_01.id,
        type: 'Member',
        memberId: SAMPLE_MEMBER.id,
      })
    })

    // Close Sheet and open Console PC -> simulate 422 pricing_rule_missing_for_pc_class
    fireEvent.click(within(dialog).getByRole('button', { name: /close/i }))
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    })

    startSpy.mockRejectedValueOnce(
      new ApiError(422, 'pricing_rule_missing_for_pc_class', 'Tariff missing for Console'),
    )

    fireEvent.click(screen.getByTestId(`pc-card-${PC_CONSOLE.id}`))
    const consoleDialog = await screen.findByRole('dialog')
    fireEvent.click(within(consoleDialog).getByRole('tab', { name: /prabayar/i }))
    fireEvent.click(within(consoleDialog).getByRole('button', { name: /mulai sesi/i }))

    expect(await within(consoleDialog).findByRole('alert')).toHaveTextContent(
      /tarif untuk kelas pc ini belum diatur/i,
    )
  })

  it('handles Extend, Move, Pause, Send Message, and requires confirmation for End/Restart/Shutdown/Lock-active', async () => {
    const extendSpy = vi.spyOn(api, 'extendSession').mockResolvedValue(ACTIVE_SESSION_PC02)
    const moveSpy = vi
      .spyOn(api, 'moveSession')
      .mockResolvedValue({ ...ACTIVE_SESSION_PC02, deviceId: PC_01.id })
    const pauseSpy = vi
      .spyOn(api, 'pauseSession')
      .mockResolvedValue({ ...ACTIVE_SESSION_PC02, status: 'Paused' })
    const endSpy = vi
      .spyOn(api, 'endSession')
      .mockResolvedValue({ ...ACTIVE_SESSION_PC02, status: 'Closed', charged: 5000 })
    const cmdSpy = vi
      .spyOn(api, 'sendDeviceCommand')
      .mockImplementation(async (deviceId, kind) => makeCommandResult(deviceId, kind))

    renderDashboardPage()

    // Open active PC-02 Sheet
    fireEvent.click(await screen.findByTestId(`pc-card-${PC_02.id}`))
    const sheet = await screen.findByRole('dialog')

    // Extend prepaid session
    fireEvent.click(within(sheet).getByRole('button', { name: /^tambah$/i }))
    await waitFor(() => {
      expect(extendSpy).toHaveBeenCalledWith(ACTIVE_SESSION_PC02.id, {
        additionalAmount: 5000,
        additionalMinutes: null,
      })
    })

    // Move session to available PC-01
    const moveSelect = within(sheet).getByLabelText(/pindah pc/i)
    fireEvent.change(moveSelect, { target: { value: PC_01.id } })
    fireEvent.click(within(sheet).getByRole('button', { name: /pindahkan/i }))
    await waitFor(() => {
      expect(moveSpy).toHaveBeenCalledWith(ACTIVE_SESSION_PC02.id, PC_01.id)
    })

    // Pause session
    fireEvent.click(within(sheet).getByRole('button', { name: /jeda sesi/i }))
    await waitFor(() => {
      expect(pauseSpy).toHaveBeenCalledWith(ACTIVE_SESSION_PC02.id)
    })

    // Send Message command
    const messageInput = within(sheet).getByLabelText(/kirim pesan ke layar pc/i)
    fireEvent.change(messageInput, { target: { value: 'Waktu hampir habis' } })
    fireEvent.click(within(sheet).getByRole('button', { name: /kirim pesan/i }))
    await waitFor(() => {
      expect(cmdSpy).toHaveBeenCalledWith(PC_02.id, 'message', {
        text: 'Waktu hampir habis',
        delaySeconds: undefined,
      })
    })

    // Destructive: End Session MUST prompt confirmation first
    fireEvent.click(within(sheet).getByRole('button', { name: /akhiri sesi/i }))
    expect(endSpy).not.toHaveBeenCalled()
    fireEvent.click(await screen.findByTestId('confirm-destructive-action'))
    await waitFor(() => {
      expect(endSpy).toHaveBeenCalledWith(ACTIVE_SESSION_PC02.id, 'OperatorClosed')
    })

    // Destructive: Lock while session is active MUST prompt confirmation first
    fireEvent.click(within(sheet).getByRole('button', { name: /kunci \(l\)/i }))
    expect(cmdSpy).not.toHaveBeenCalledWith(PC_02.id, 'lock', expect.anything())
    fireEvent.click(await screen.findByTestId('confirm-destructive-action'))
    await waitFor(() => {
      expect(cmdSpy).toHaveBeenCalledWith(PC_02.id, 'lock', {
        text: undefined,
        delaySeconds: undefined,
      })
    })

    // Destructive: Restart MUST prompt confirmation first
    fireEvent.click(within(sheet).getByRole('button', { name: /restart/i }))
    expect(cmdSpy).not.toHaveBeenCalledWith(PC_02.id, 'restart', expect.anything())
    fireEvent.click(await screen.findByTestId('confirm-destructive-action'))
    await waitFor(() => {
      expect(cmdSpy).toHaveBeenCalledWith(PC_02.id, 'restart', {
        text: undefined,
        delaySeconds: 10,
      })
    })

    // Destructive: Shutdown MUST prompt confirmation first
    fireEvent.click(within(sheet).getByRole('button', { name: /matikan/i }))
    expect(cmdSpy).not.toHaveBeenCalledWith(PC_02.id, 'shutdown', expect.anything())
    fireEvent.click(await screen.findByTestId('confirm-destructive-action'))
    await waitFor(() => {
      expect(cmdSpy).toHaveBeenCalledWith(PC_02.id, 'shutdown', {
        text: undefined,
        delaySeconds: 10,
      })
    })
  })

  it('supports keyboard shortcuts (Ctrl+K, digits+Enter, ?, T/M/L) and suppresses them while typing in inputs', async () => {
    const cmdSpy = vi
      .spyOn(api, 'sendDeviceCommand')
      .mockImplementation(async (deviceId, kind) => makeCommandResult(deviceId, kind))

    renderDashboardPage()
    await screen.findByTestId(`pc-card-${PC_12.id}`)

    // Typing inside search input MUST NOT trigger digit buffer or shortcuts dialog
    const searchInput = screen.getByPlaceholderText(/cari pc atau member/i)
    searchInput.focus()
    fireEvent.keyDown(searchInput, { key: '1' })
    fireEvent.keyDown(searchInput, { key: '2' })
    fireEvent.keyDown(searchInput, { key: '?' })
    fireEvent.keyDown(searchInput, { key: 't' })
    fireEvent.keyDown(searchInput, { key: 'm' })
    fireEvent.keyDown(searchInput, { key: 'l' })
    expect(screen.queryByTestId('digit-buffer-indicator')).not.toBeInTheDocument()
    expect(screen.queryByText(/pintasan keyboard operator/i)).not.toBeInTheDocument()
    searchInput.blur()

    // Press '?' -> opens Keyboard Shortcuts Dialog
    fireEvent.keyDown(window, { key: '?' })
    const helpDialog = await screen.findByRole('dialog', { name: /pintasan keyboard operator/i })
    fireEvent.click(within(helpDialog).getByRole('button', { name: /close/i }))
    await waitFor(() => {
      expect(screen.queryByText(/pintasan keyboard operator/i)).not.toBeInTheDocument()
    })

    // Press Ctrl+K -> opens Command Palette and selects PC-12 with Enter
    fireEvent.keyDown(window, { key: 'k', ctrlKey: true })
    const paletteInput = await screen.findByPlaceholderText(
      /ketik nama pc, nomor pc, grup, atau nama member/i,
    )
    fireEvent.change(paletteInput, { target: { value: 'VIP-12' } })
    fireEvent.keyDown(paletteInput, { key: 'Enter' })
    const pc12SheetFromPalette = await screen.findByRole('dialog', { name: /pc-12/i })
    expect(pc12SheetFromPalette).toBeInTheDocument()

    // Close Sheet, then type digits '1' + '2' + Enter -> opens PC-12 Sheet
    fireEvent.click(within(pc12SheetFromPalette).getByRole('button', { name: /close/i }))
    await waitFor(() => {
      expect(screen.queryByRole('dialog')).not.toBeInTheDocument()
    })

    fireEvent.keyDown(window, { key: '1' })
    fireEvent.keyDown(window, { key: '2' })
    expect(screen.getByTestId('digit-buffer-indicator')).toHaveTextContent('12')
    fireEvent.keyDown(window, { key: 'Enter' })

    const sheet = await screen.findByRole('dialog', { name: /pc-12/i })
    expect(sheet).toBeInTheDocument()

    // Single-letter shortcuts while Sheet is open (M -> message input, T -> start amount input, L -> lock PC-12)
    fireEvent.keyDown(window, { key: 'm' })
    await waitFor(() => {
      expect(document.activeElement).toBe(within(sheet).getByLabelText(/kirim pesan ke layar pc/i))
    })

    ;(document.activeElement as HTMLElement).blur()
    fireEvent.keyDown(window, { key: 't' })
    await waitFor(() => {
      expect(document.activeElement).toBe(within(sheet).getByLabelText(/nominal rupiah/i))
    })

    ;(document.activeElement as HTMLElement).blur()
    fireEvent.keyDown(window, { key: 'l' })
    await waitFor(() => {
      expect(cmdSpy).toHaveBeenCalledWith(PC_12.id, 'lock', {
        text: undefined,
        delaySeconds: undefined,
      })
    })
  })

  it('syncs realtime DashboardHub events (DeviceStatusChanged, SessionChanged, AlertRaised) and toggles dark theme', async () => {
    let capturedHandlers: DashboardHubHandlers | null = null

    setDashboardHubClientFactory(() => ({
      async start(handlers) {
        capturedHandlers = handlers
      },
      async stop() {
        // noop
      },
    }))

    vi.spyOn(api, 'getPublicInfo').mockResolvedValue(PUBLIC_INFO)
    vi.spyOn(api, 'getMe').mockResolvedValue(OPERATOR_USER)
    vi.spyOn(api, 'listDevices').mockResolvedValue([PC_01, PC_02])
    vi.spyOn(api, 'listDeviceGroups').mockResolvedValue([GROUP_REGULAR])
    const listSessionsSpy = vi
      .spyOn(api, 'listSessions')
      .mockResolvedValue([ACTIVE_SESSION_PC02])

    const queryClient = new QueryClient({
      defaultOptions: {
        queries: { retry: false },
        mutations: { retry: false },
      },
    })

    render(
      <QueryClientProvider client={queryClient}>
        <MemoryRouter initialEntries={['/']}>
          <AppRoutes />
        </MemoryRouter>
      </QueryClientProvider>,
    )

    expect(await screen.findByTestId(`pc-card-${PC_01.id}`)).toHaveAttribute(
      'data-pc-status',
      'available',
    )

    // Realtime connection badge should show Live
    await waitFor(() => {
      expect(screen.getByTestId('realtime-status-badge')).toHaveTextContent('Live')
    })
    expect(capturedHandlers).not.toBeNull()

    // Toggle dark theme in topbar -> adds/removes .dark class on <html>
    expect(document.documentElement.classList.contains('dark')).toBe(false)
    const themeToggle = screen.getByRole('button', { name: /ganti tema gelap\/terang/i })
    fireEvent.click(themeToggle)
    expect(document.documentElement.classList.contains('dark')).toBe(true)
    fireEvent.click(themeToggle)
    expect(document.documentElement.classList.contains('dark')).toBe(false)

    // Push DeviceStatusChanged -> PC-01 immediately turns Tamper ("Bermasalah")
    act(() => {
      capturedHandlers!.onDeviceStatusChanged({
        deviceId: PC_01.id,
        deviceName: PC_01.name,
        status: 'Tamper',
        lastSeenAtUtc: '2026-12-15T05:01:00Z',
        occurredAtUtc: '2026-12-15T05:01:00Z',
      })
    })
    await waitFor(() => {
      const card = screen.getByTestId(`pc-card-${PC_01.id}`)
      expect(card).toHaveAttribute('data-pc-status', 'tamper')
      expect(card).toHaveTextContent('Bermasalah')
    })

    // Push SessionChanged -> refetches active sessions
    const callsBefore = listSessionsSpy.mock.calls.length
    act(() => {
      capturedHandlers!.onSessionChanged({
        sessionId: ACTIVE_SESSION_PC02.id,
        deviceId: PC_02.id,
        status: 'Closed',
        occurredAtUtc: '2026-12-15T05:01:05Z',
      })
    })
    await waitFor(() => {
      expect(listSessionsSpy.mock.calls.length).toBeGreaterThan(callsBefore)
    })

    // Push AlertRaised ("OperatorCalled") -> topbar unread badge updates & "Buka PC" opens Sheet
    act(() => {
      capturedHandlers!.onAlertRaised({
        deviceId: PC_01.id,
        severity: 'Info',
        kind: 'OperatorCalled',
        detail: 'PC-01 meminta bantuan kasir',
        occurredAtUtc: '2026-12-15T05:01:10Z',
      })
    })
    expect(await screen.findByTestId('alerts-unread-badge')).toHaveTextContent('1')

    fireEvent.click(screen.getByRole('button', { name: /notifikasi/i }))
    expect(screen.getByText(/pc-01 meminta bantuan kasir/i)).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: /buka pc/i }))
    expect(await screen.findByRole('dialog', { name: /pc-01/i })).toBeInTheDocument()
  })

  it('renders 100 dummy PCs smoothly in under 2000ms', async () => {
    const devices100: DeviceItem[] = Array.from({ length: 100 }, (_, i) => {
      const num = i + 1
      const isVip = num > 70
      const isUsed = num <= 40
      return {
        id: `01900000-0000-7000-8000-${String(num).padStart(12, '0')}`,
        name: `PC-${String(num).padStart(3, '0')}`,
        mac: `AA:BB:CC:DD:00:${num.toString(16).padStart(2, '0').toUpperCase()}`,
        hostname: `HOST-${num}`,
        ip: `192.168.10.${num}`,
        groupId: isVip ? GROUP_VIP.id : GROUP_REGULAR.id,
        groupName: isVip ? GROUP_VIP.name : GROUP_REGULAR.name,
        pcClass: isVip ? 'VIP' : 'Regular',
        status: isUsed ? 'InUse' : num === 99 ? 'Tamper' : num === 100 ? 'Offline' : 'Locked',
        clientVersion: '1.0.0',
        lastSeenAt: '2026-12-15T05:00:00Z',
        isPaired: true,
        isRevoked: false,
        revokedAt: null,
        createdAt: '2026-12-15T01:00:00Z',
      }
    })

    const sessions40: SessionItem[] = devices100.slice(0, 40).map((d, idx) => ({
      id: `01900000-0000-7000-9000-${String(idx + 1).padStart(12, '0')}`,
      deviceId: d.id,
      deviceName: d.name,
      memberId: null,
      memberName: idx % 2 === 0 ? `Member ${idx + 1}` : null,
      type: idx % 3 === 0 ? 'PostpaidGuest' : 'PrepaidGuest',
      status: 'Active',
      startedAtUtc: '2026-12-15T04:00:00Z',
      endedAtUtc: null,
      lastSeenAtUtc: '2026-12-15T05:00:00Z',
      prepaidCredit: 10000,
      charged: 0,
      estimatedTotal: 5000,
      remainingSeconds: idx % 3 === 0 ? null : idx < 5 ? 300 : 3600,
      walletBalance: null,
      endReason: null,
      postpaidStatus: idx % 3 === 0 ? 'PendingPayment' : 'NotApplicable',
      pricingAnomalyFlagged: false,
      version: 1,
      segments: [],
    }))

    const start = performance.now()
    const { container } = renderDashboardPage(
      devices100,
      [GROUP_REGULAR, GROUP_VIP],
      sessions40,
    )

    await screen.findByTestId(`pc-card-${devices100[99].id}`)
    const elapsedMs = performance.now() - start

    const renderedCards = container.querySelectorAll('[data-pc-status]')
    expect(renderedCards.length).toBe(100)
    expect(elapsedMs).toBeLessThan(2000)
  })
})
