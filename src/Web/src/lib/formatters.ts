import type { DeviceItem, SessionItem } from './api'

export type PcDisplayStatus =
  | 'available'
  | 'inUse'
  | 'expiring'
  | 'offline'
  | 'maintenance'
  | 'tamper'

export const EXPIRING_THRESHOLD_SECONDS = 600

export function formatRupiah(amount: number): string {
  const safeInt = Math.trunc(Number.isFinite(amount) ? amount : 0)
  const sign = safeInt < 0 ? '-' : ''
  const formatted = Math.abs(safeInt).toLocaleString('id-ID')
  return `${sign}Rp ${formatted}`
}

export function formatDurationSeconds(totalSeconds: number): string {
  const safe = Math.max(0, Math.floor(totalSeconds))
  const hours = Math.floor(safe / 3600)
  const minutes = Math.floor((safe % 3600) / 60)
  const seconds = safe % 60
  return [hours, minutes, seconds].map((n) => String(n).padStart(2, '0')).join(':')
}

export function extractPcNumber(deviceName: string): number | null {
  const match = deviceName.match(/(\d+)(?!.*\d)/)
  if (!match) {
    return null
  }
  const parsed = Number.parseInt(match[1], 10)
  return Number.isNaN(parsed) ? null : parsed
}

export function derivePcDisplayStatus(
  device: DeviceItem,
  activeSession: SessionItem | null,
  liveRemainingSeconds: number | null,
): PcDisplayStatus {
  if (device.status === 'Tamper') {
    return 'tamper'
  }
  if (device.status === 'Maintenance') {
    return 'maintenance'
  }
  if (device.status === 'Offline') {
    return 'offline'
  }
  if (
    device.status === 'Expiring' ||
    (activeSession !== null &&
      activeSession.status === 'Active' &&
      liveRemainingSeconds !== null &&
      liveRemainingSeconds <= EXPIRING_THRESHOLD_SECONDS)
  ) {
    return 'expiring'
  }
  if (device.status === 'InUse' || activeSession !== null) {
    return 'inUse'
  }
  return 'available'
}
