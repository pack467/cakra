import type { LucideIcon } from 'lucide-react'
import {
  AlertTriangle,
  CheckCircle2,
  MonitorPlay,
  PowerOff,
  ShieldAlert,
  Wrench,
} from 'lucide-react'
import type { DeviceItem, SessionItem } from '@/lib/api'
import {
  derivePcDisplayStatus,
  extractPcNumber,
  type PcDisplayStatus,
} from '@/lib/formatters'

export interface PcStatusVisual {
  status: PcDisplayStatus
  Icon: LucideIcon
  labelKey: string
  cardClass: string
  badgeClass: string
  dotClass: string
}

export const PC_STATUS_VISUALS: Record<PcDisplayStatus, PcStatusVisual> = {
  available: {
    status: 'available',
    Icon: CheckCircle2,
    labelKey: 'operator.status.available',
    cardClass:
      'border-status-available-border bg-status-available-bg/70 hover:border-status-available',
    badgeClass: 'bg-status-available/15 text-status-available border-status-available-border',
    dotClass: 'bg-status-available',
  },
  inUse: {
    status: 'inUse',
    Icon: MonitorPlay,
    labelKey: 'operator.status.inUse',
    cardClass: 'border-status-inuse-border bg-status-inuse-bg/75 hover:border-status-inuse',
    badgeClass: 'bg-status-inuse/15 text-status-inuse border-status-inuse-border',
    dotClass: 'bg-status-inuse',
  },
  expiring: {
    status: 'expiring',
    Icon: AlertTriangle,
    labelKey: 'operator.status.expiring',
    cardClass:
      'border-status-expiring-border bg-status-expiring-bg/85 hover:border-status-expiring',
    badgeClass: 'bg-status-expiring/15 text-status-expiring border-status-expiring-border',
    dotClass: 'bg-status-expiring',
  },
  offline: {
    status: 'offline',
    Icon: PowerOff,
    labelKey: 'operator.status.offline',
    cardClass: 'border-status-offline-border bg-status-offline-bg/75 hover:border-status-offline',
    badgeClass: 'bg-status-offline/15 text-status-offline border-status-offline-border',
    dotClass: 'bg-status-offline',
  },
  maintenance: {
    status: 'maintenance',
    Icon: Wrench,
    labelKey: 'operator.status.maintenance',
    cardClass:
      'border-status-maintenance-border bg-status-maintenance-bg/75 hover:border-status-maintenance',
    badgeClass:
      'bg-status-maintenance/15 text-status-maintenance border-status-maintenance-border',
    dotClass: 'bg-status-maintenance',
  },
  tamper: {
    status: 'tamper',
    Icon: ShieldAlert,
    labelKey: 'operator.status.tamper',
    cardClass:
      'border-status-tamper bg-status-tamper-bg/90 ring-1 ring-status-tamper/40 hover:border-status-tamper',
    badgeClass: 'bg-status-tamper/15 text-status-tamper border-status-tamper-border',
    dotClass: 'bg-status-tamper',
  },
}

export interface PcViewModel {
  device: DeviceItem
  session: SessionItem | null
  displayStatus: PcDisplayStatus
  liveRemainingSeconds: number | null
  liveElapsedSeconds: number | null
  isRecoveringSession: boolean
  pcNumber: number | null
}

export function buildPcViewModel(
  device: DeviceItem,
  session: SessionItem | null,
  elapsedSinceSyncSeconds: number,
  nowEpochMs: number,
): PcViewModel {
  let liveRemainingSeconds: number | null = null
  let liveElapsedSeconds: number | null = null

  if (session) {
    const isRunning = session.status === 'Active'
    if (session.remainingSeconds !== null) {
      liveRemainingSeconds = isRunning
        ? Math.max(0, session.remainingSeconds - Math.max(0, elapsedSinceSyncSeconds))
        : Math.max(0, session.remainingSeconds)
    }
    const startedMs = Date.parse(session.startedAtUtc)
    if (!Number.isNaN(startedMs)) {
      const refMs = isRunning ? nowEpochMs : Date.parse(session.lastSeenAtUtc) || nowEpochMs
      liveElapsedSeconds = Math.max(0, Math.floor((refMs - startedMs) / 1000))
    }
  }

  const displayStatus = derivePcDisplayStatus(device, session, liveRemainingSeconds)

  return {
    device,
    session,
    displayStatus,
    liveRemainingSeconds,
    liveElapsedSeconds,
    isRecoveringSession: session?.status === 'Recovering',
    pcNumber: extractPcNumber(device.name),
  }
}
