import '@testing-library/jest-dom/vitest'
import { cleanup, render, screen } from '@testing-library/react'
import { afterEach, describe, expect, it, vi } from 'vitest'
import { buildPcViewModel } from '@/components/operator/pc-status-meta'
import { PcCard } from '@/components/operator/PcCard'
import i18n from '@/i18n'
import { api, clearCsrfToken, type DeviceItem, type SessionItem } from '@/lib/api'
import {
  derivePcDisplayStatus,
  extractPcNumber,
  formatDurationSeconds,
  formatRupiah,
} from '@/lib/formatters'

function makeDevice(overrides: Partial<DeviceItem> = {}): DeviceItem {
  return {
    id: '01900000-0000-7000-8000-000000000101',
    name: 'PC-01',
    mac: 'AA:BB:CC:DD:EE:01',
    hostname: 'PC-01-HOST',
    ip: '192.168.1.101',
    groupId: '01900000-0000-7000-8000-000000000010',
    groupName: 'Reguler',
    pcClass: 'Regular',
    status: 'Locked',
    clientVersion: '1.0.0',
    lastSeenAt: '2026-12-15T05:00:00Z',
    isPaired: true,
    isRevoked: false,
    revokedAt: null,
    createdAt: '2026-12-15T01:00:00Z',
    ...overrides,
  }
}

function makeSession(overrides: Partial<SessionItem> = {}): SessionItem {
  return {
    id: '01900000-0000-7000-8000-000000000201',
    deviceId: '01900000-0000-7000-8000-000000000101',
    deviceName: 'PC-01',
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
    remainingSeconds: 1800,
    walletBalance: null,
    endReason: null,
    postpaidStatus: 'NotApplicable',
    pricingAnomalyFlagged: false,
    version: 1,
    segments: [],
    ...overrides,
  }
}

describe('formatters & PC card accessible statuses', () => {
  afterEach(async () => {
    cleanup()
    vi.restoreAllMocks()
    clearCsrfToken()
    await i18n.changeLanguage('id')
  })

  it('formats integer rupiah without decimals, formats duration, and extracts PC numbers', () => {
    expect(formatRupiah(0)).toBe('Rp 0')
    expect(formatRupiah(5000)).toBe('Rp 5.000')
    expect(formatRupiah(12500.99)).toBe('Rp 12.500')
    expect(formatRupiah(-2500)).toBe('-Rp 2.500')

    expect(formatDurationSeconds(0)).toBe('00:00:00')
    expect(formatDurationSeconds(3665)).toBe('01:01:05')
    expect(formatDurationSeconds(-10)).toBe('00:00:00')

    expect(extractPcNumber('PC-12')).toBe(12)
    expect(extractPcNumber('VIP 04')).toBe(4)
    expect(extractPcNumber('Kasir Utama')).toBeNull()
  })

  it('renders all 6 PC statuses with accessible icon + text badge', () => {
    const nowMs = Date.parse('2026-12-15T05:00:00Z')
    const onSelect = vi.fn()

    const cases: Array<{
      expectedStatus: string
      expectedLabel: string
      expectedExtraText?: string
      device: DeviceItem
      session: SessionItem | null
    }> = [
      {
        expectedStatus: 'available',
        expectedLabel: 'Tersedia',
        expectedExtraText: 'Siap dipakai',
        device: makeDevice({ id: 'dev-avail', name: 'PC-01', status: 'Locked' }),
        session: null,
      },
      {
        expectedStatus: 'inUse',
        expectedLabel: 'Dipakai',
        expectedExtraText: 'Budi Santoso',
        device: makeDevice({ id: 'dev-member', name: 'PC-02', status: 'InUse' }),
        session: makeSession({
          deviceId: 'dev-member',
          type: 'Member',
          memberId: 'mem-1',
          memberName: 'Budi Santoso',
          walletBalance: 25000,
          remainingSeconds: 3600,
          status: 'Paused',
        }),
      },
      {
        expectedStatus: 'inUse',
        expectedLabel: 'Dipakai',
        expectedExtraText: 'Tamu Pascabayar',
        device: makeDevice({ id: 'dev-postpaid', name: 'PC-03', status: 'InUse' }),
        session: makeSession({
          deviceId: 'dev-postpaid',
          type: 'PostpaidGuest',
          remainingSeconds: null,
          estimatedTotal: 7500,
          startedAtUtc: '2026-12-15T04:30:00Z',
        }),
      },
      {
        expectedStatus: 'expiring',
        expectedLabel: 'Hampir Habis',
        expectedExtraText: '00:07:00',
        device: makeDevice({ id: 'dev-expiring', name: 'PC-04', status: 'InUse' }),
        session: makeSession({
          deviceId: 'dev-expiring',
          type: 'PrepaidGuest',
          remainingSeconds: 420,
        }),
      },
      {
        expectedStatus: 'offline',
        expectedLabel: 'Offline',
        expectedExtraText: 'Memulihkan Sesi',
        device: makeDevice({ id: 'dev-offline', name: 'PC-05', status: 'Offline' }),
        session: makeSession({
          deviceId: 'dev-offline',
          status: 'Recovering',
          remainingSeconds: 1200,
        }),
      },
      {
        expectedStatus: 'maintenance',
        expectedLabel: 'Teknisi',
        expectedExtraText: 'Sedang dalam mode teknisi',
        device: makeDevice({ id: 'dev-maint', name: 'PC-06', status: 'Maintenance' }),
        session: null,
      },
      {
        expectedStatus: 'tamper',
        expectedLabel: 'Bermasalah',
        expectedExtraText: 'Perlu pemeriksaan operator',
        device: makeDevice({ id: 'dev-tamper', name: 'PC-07', status: 'Tamper' }),
        session: null,
      },
    ]

    for (const c of cases) {
      const vm = buildPcViewModel(c.device, c.session, 0, nowMs)
      expect(derivePcDisplayStatus(c.device, c.session, vm.liveRemainingSeconds)).toBe(
        c.expectedStatus,
      )

      const { container } = render(
        <PcCard vm={vm} touchMode={false} selected={false} onSelect={onSelect} />,
      )

      const card = screen.getByTestId(`pc-card-${c.device.id}`)
      expect(card).toHaveAttribute('data-pc-status', c.expectedStatus)
      expect(card).toHaveTextContent(c.expectedLabel)
      expect(card.querySelectorAll('svg').length).toBeGreaterThanOrEqual(1)
      if (c.expectedExtraText) {
        expect(card).toHaveTextContent(c.expectedExtraText)
      }
      if (c.device.id === 'dev-member') {
        expect(card).toHaveTextContent('Dijeda')
        expect(card).toHaveTextContent('Rp 25.000')
      }
      if (c.device.id === 'dev-postpaid') {
        expect(card).toHaveTextContent('00:30:00')
        expect(card).toHaveTextContent('Rp 7.500')
      }
      expect(container).toBeTruthy()
      cleanup()
    }
  })

  it('sends a valid UUID commandId in JSON payload for device commands', async () => {
    const fetchMock = vi.spyOn(globalThis, 'fetch').mockImplementation(async (input) => {
      const url = typeof input === 'string' ? input : input.toString()
      if (url === '/api/auth/antiforgery') {
        return new Response(JSON.stringify({ token: 'xsrf-test-token' }), {
          status: 200,
          headers: { 'Content-Type': 'application/json' },
        })
      }
      return new Response(
        JSON.stringify({
          commandId: '01900000-0000-7000-8000-000000009999',
          deviceId: 'dev-1',
          type: 'Message',
          status: 'Acked',
          attempts: 1,
          error: null,
          issuedAtUtc: '2026-12-15T05:00:00Z',
          ackedAtUtc: '2026-12-15T05:00:01Z',
          wasIdempotentReplay: false,
        }),
        { status: 200, headers: { 'Content-Type': 'application/json' } },
      )
    })

    await api.sendDeviceCommand('dev-1', 'message', { text: 'Halo pelanggan' })

    const commandCall = fetchMock.mock.calls.find(
      ([url]) => url === '/api/devices/dev-1/commands/message',
    )
    expect(commandCall).toBeDefined()
    const init = commandCall![1] as RequestInit
    expect(init.method).toBe('POST')
    expect((init.headers as Record<string, string>)['X-XSRF-TOKEN']).toBe('xsrf-test-token')

    const parsedBody = JSON.parse(String(init.body)) as { commandId: string; text: string }
    expect(parsedBody.text).toBe('Halo pelanggan')
    expect(parsedBody.commandId).toMatch(
      /^[0-9a-f]{8}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{4}-[0-9a-f]{12}$/i,
    )
  })
})
