import { useCallback, useEffect, useMemo, useRef, useState } from 'react'
import { useQuery } from '@tanstack/react-query'
import {
  Hand,
  HelpCircle,
  LayoutGrid,
  Monitor,
  Search,
  Table2,
} from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { CommandPaletteDialog } from '@/components/operator/CommandPaletteDialog'
import { KeyboardShortcutsDialog } from '@/components/operator/KeyboardShortcutsDialog'
import { PcActionSheet } from '@/components/operator/PcActionSheet'
import { PcCard } from '@/components/operator/PcCard'
import {
  buildPcViewModel,
  PC_STATUS_VISUALS,
  type PcViewModel,
} from '@/components/operator/pc-status-meta'
import { PcTable } from '@/components/operator/PcTable'
import { Alert } from '@/components/ui/alert'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { api, type SessionItem } from '@/lib/api'
import { formatApiError } from '@/lib/error-messages'
import type { PcDisplayStatus } from '@/lib/formatters'
import { cn } from '@/lib/utils'
import { useOperatorStore } from '@/stores/operator-store'

const STATUS_FILTER_ORDER: PcDisplayStatus[] = [
  'available',
  'inUse',
  'expiring',
  'offline',
  'maintenance',
  'tamper',
]

function isEditableTarget(target: EventTarget | null): boolean {
  if (!(target instanceof HTMLElement)) {
    return false
  }
  const tag = target.tagName
  if (tag === 'INPUT' || tag === 'TEXTAREA' || tag === 'SELECT') {
    return true
  }
  return target.isContentEditable
}

export function OperatorDashboardPage() {
  const { t } = useTranslation()

  const viewMode = useOperatorStore((s) => s.viewMode)
  const setViewMode = useOperatorStore((s) => s.setViewMode)
  const touchMode = useOperatorStore((s) => s.touchMode)
  const toggleTouchMode = useOperatorStore((s) => s.toggleTouchMode)
  const selectedGroupId = useOperatorStore((s) => s.selectedGroupId)
  const setSelectedGroupId = useOperatorStore((s) => s.setSelectedGroupId)
  const statusFilter = useOperatorStore((s) => s.statusFilter)
  const setStatusFilter = useOperatorStore((s) => s.setStatusFilter)
  const searchQuery = useOperatorStore((s) => s.searchQuery)
  const setSearchQuery = useOperatorStore((s) => s.setSearchQuery)
  const selectedDeviceId = useOperatorStore((s) => s.selectedDeviceId)
  const selectDevice = useOperatorStore((s) => s.selectDevice)
  const commandPaletteOpen = useOperatorStore((s) => s.commandPaletteOpen)
  const setCommandPaletteOpen = useOperatorStore((s) => s.setCommandPaletteOpen)
  const shortcutsHelpOpen = useOperatorStore((s) => s.shortcutsHelpOpen)
  const setShortcutsHelpOpen = useOperatorStore((s) => s.setShortcutsHelpOpen)

  const [digitBuffer, setDigitBuffer] = useState('')
  const digitBufferRef = useRef('')
  const digitResetTimerRef = useRef<number | null>(null)

  const devicesQuery = useQuery({
    queryKey: ['devices'],
    queryFn: () => api.listDevices(),
  })

  const groupsQuery = useQuery({
    queryKey: ['device-groups'],
    queryFn: () => api.listDeviceGroups(),
  })

  const sessionsQuery = useQuery({
    queryKey: ['sessions', 'active'],
    queryFn: () => api.listSessions({ activeOnly: true }),
    refetchInterval: 30_000,
  })

  // Visual 1-second interpolation anchored to monotonic performance.now() when active sessions exist.
  const syncAnchorRef = useRef<{ syncedAtPerfMs: number; dataUpdatedAt: number }>({
    syncedAtPerfMs: 0,
    dataUpdatedAt: 0,
  })
  const [tickSnapshot, setTickSnapshot] = useState<{ elapsedSec: number; nowEpochMs: number }>({
    elapsedSec: 0,
    nowEpochMs: 0,
  })

  const hasRunningSession = (sessionsQuery.data ?? []).some((s) => s.status === 'Active')

  useEffect(() => {
    syncAnchorRef.current = {
      syncedAtPerfMs: performance.now(),
      dataUpdatedAt: sessionsQuery.dataUpdatedAt,
    }
    const id = window.setTimeout(() => {
      setTickSnapshot({ elapsedSec: 0, nowEpochMs: Date.now() })
    }, 0)
    return () => window.clearTimeout(id)
  }, [sessionsQuery.dataUpdatedAt])

  useEffect(() => {
    if (!hasRunningSession) {
      return
    }
    const interval = window.setInterval(() => {
      const elapsedSec = Math.floor((performance.now() - syncAnchorRef.current.syncedAtPerfMs) / 1000)
      setTickSnapshot({ elapsedSec: Math.max(0, elapsedSec), nowEpochMs: Date.now() })
    }, 1000)
    return () => window.clearInterval(interval)
  }, [hasRunningSession])

  const sessionsByDeviceId = useMemo(() => {
    const map = new Map<string, SessionItem>()
    for (const session of sessionsQuery.data ?? []) {
      if (session.status !== 'Closed') {
        map.set(session.deviceId, session)
      }
    }
    return map
  }, [sessionsQuery.data])

  const allViewModels = useMemo<PcViewModel[]>(() => {
    const devices = devicesQuery.data ?? []
    return devices
      .filter((d) => !d.isRevoked)
      .map((device) =>
        buildPcViewModel(
          device,
          sessionsByDeviceId.get(device.id) ?? null,
          tickSnapshot.elapsedSec,
          tickSnapshot.nowEpochMs || Date.parse(device.lastSeenAt ?? device.createdAt) || 0,
        ),
      )
  }, [devicesQuery.data, sessionsByDeviceId, tickSnapshot.elapsedSec, tickSnapshot.nowEpochMs])

  const statusCounts = useMemo(() => {
    const counts: Record<PcDisplayStatus, number> = {
      available: 0,
      inUse: 0,
      expiring: 0,
      offline: 0,
      maintenance: 0,
      tamper: 0,
    }
    for (const vm of allViewModels) {
      counts[vm.displayStatus]++
    }
    return counts
  }, [allViewModels])

  const filteredViewModels = useMemo(() => {
    const q = searchQuery.trim().toLowerCase()
    return allViewModels.filter((vm) => {
      if (selectedGroupId !== 'all' && vm.device.groupId !== selectedGroupId) {
        return false
      }
      if (statusFilter !== 'all' && vm.displayStatus !== statusFilter) {
        return false
      }
      if (q) {
        const haystacks = [
          vm.device.name,
          vm.device.hostname ?? '',
          vm.device.groupName ?? '',
          vm.session?.memberName ?? '',
          vm.pcNumber !== null ? String(vm.pcNumber) : '',
        ]
        if (!haystacks.some((h) => h.toLowerCase().includes(q))) {
          return false
        }
      }
      return true
    })
  }, [allViewModels, searchQuery, selectedGroupId, statusFilter])

  const selectedVm = useMemo(
    () => (selectedDeviceId ? allViewModels.find((vm) => vm.device.id === selectedDeviceId) ?? null : null),
    [allViewModels, selectedDeviceId],
  )

  const availableMoveTargets = useMemo(
    () =>
      allViewModels.filter(
        (vm) =>
          vm.displayStatus === 'available' &&
          !vm.session &&
          vm.device.id !== selectedDeviceId,
      ),
    [allViewModels, selectedDeviceId],
  )

  const handleSelectDevice = useCallback(
    (deviceId: string) => {
      selectDevice(deviceId)
    },
    [selectDevice],
  )

  // Global operator keyboard shortcuts (Ctrl+K, digits+Enter, T, M, L, ?).
  useEffect(() => {
    function clearDigits() {
      digitBufferRef.current = ''
      setDigitBuffer('')
      if (digitResetTimerRef.current !== null) {
        window.clearTimeout(digitResetTimerRef.current)
        digitResetTimerRef.current = null
      }
    }

    function handleKeyDown(event: KeyboardEvent) {
      // Ctrl+K / Cmd+K works anywhere.
      if ((event.ctrlKey || event.metaKey) && event.key.toLowerCase() === 'k') {
        event.preventDefault()
        setCommandPaletteOpen(!commandPaletteOpen)
        return
      }

      if (isEditableTarget(event.target) || event.ctrlKey || event.metaKey || event.altKey) {
        return
      }

      if (event.key === '?') {
        event.preventDefault()
        setShortcutsHelpOpen(true)
        return
      }

      if (event.key === 'Escape' && digitBufferRef.current) {
        clearDigits()
        return
      }

      // Digits + Enter opens the PC whose number matches (e.g. "12" + Enter -> PC-12).
      if (/^[0-9]$/.test(event.key) && !commandPaletteOpen && !shortcutsHelpOpen) {
        const next = (digitBufferRef.current + event.key).slice(0, 4)
        digitBufferRef.current = next
        setDigitBuffer(next)
        if (digitResetTimerRef.current !== null) {
          window.clearTimeout(digitResetTimerRef.current)
        }
        digitResetTimerRef.current = window.setTimeout(clearDigits, 2000)
        return
      }

      if (event.key === 'Enter' && digitBufferRef.current) {
        event.preventDefault()
        const num = Number.parseInt(digitBufferRef.current, 10)
        clearDigits()
        const exactMatch = allViewModels.find((vm) => vm.pcNumber === num)
        const fallback = num >= 1 && num <= allViewModels.length ? allViewModels[num - 1] : null
        const target = exactMatch ?? fallback
        if (target) {
          selectDevice(target.device.id)
        }
        return
      }

      // Single-letter action shortcuts when a PC panel is open.
      if (selectedDeviceId && !commandPaletteOpen && !shortcutsHelpOpen) {
        const lower = event.key.toLowerCase()
        if (lower === 't') {
          event.preventDefault()
          selectDevice(selectedDeviceId, 'extend')
        } else if (lower === 'm') {
          event.preventDefault()
          selectDevice(selectedDeviceId, 'message')
        } else if (lower === 'l') {
          event.preventDefault()
          selectDevice(selectedDeviceId, 'lock')
        }
      }
    }

    window.addEventListener('keydown', handleKeyDown)
    return () => {
      window.removeEventListener('keydown', handleKeyDown)
      if (digitResetTimerRef.current !== null) {
        window.clearTimeout(digitResetTimerRef.current)
      }
    }
  }, [
    allViewModels,
    commandPaletteOpen,
    selectDevice,
    selectedDeviceId,
    setCommandPaletteOpen,
    setShortcutsHelpOpen,
    shortcutsHelpOpen,
  ])

  const loadError = devicesQuery.error ?? groupsQuery.error ?? sessionsQuery.error

  return (
    <div className="flex flex-col gap-4">
      <div className="flex flex-wrap items-start justify-between gap-3">
        <div>
          <h1 className="text-2xl font-semibold tracking-tight">{t('operator.title')}</h1>
          <p className="text-muted-foreground text-sm">{t('operator.subtitle')}</p>
        </div>

        {digitBuffer && (
          <div
            data-testid="digit-buffer-indicator"
            className="bg-primary text-primary-foreground rounded-full px-3 py-1 font-mono text-xs font-semibold shadow-sm"
          >
            {t('operator.shortcuts.digitBufferIndicator', { digits: digitBuffer })}
          </div>
        )}
      </div>

      {loadError && (
        <Alert variant="destructive" role="alert">
          {formatApiError(loadError, t)}
        </Alert>
      )}

      {/* Status Summary KPI Filter Pills */}
      <div className="flex flex-wrap items-center gap-2" role="group" aria-label={t('operator.title')}>
        <Button
          type="button"
          size={touchMode ? 'default' : 'sm'}
          variant={statusFilter === 'all' ? 'default' : 'outline'}
          className={cn(touchMode && 'min-h-12 px-4')}
          onClick={() => setStatusFilter('all')}
        >
          <Monitor className="size-3.5" aria-hidden="true" />
          <span>{t('operator.status.all')}</span>
          <span className="font-mono text-xs opacity-80">({allViewModels.length})</span>
        </Button>

        {STATUS_FILTER_ORDER.map((status) => {
          const visual = PC_STATUS_VISUALS[status]
          const Icon = visual.Icon
          const active = statusFilter === status
          return (
            <Button
              key={status}
              type="button"
              size={touchMode ? 'default' : 'sm'}
              variant={active ? 'default' : 'outline'}
              className={cn(touchMode && 'min-h-12 px-4')}
              onClick={() => setStatusFilter(active ? 'all' : status)}
            >
              <Icon className="size-3.5" aria-hidden="true" />
              <span>{t(visual.labelKey)}</span>
              <span className="font-mono text-xs opacity-80">({statusCounts[status]})</span>
            </Button>
          )
        })}
      </div>

      {/* Group Tabs + Toolbar */}
      <div className="flex flex-col gap-3 lg:flex-row lg:items-center lg:justify-between">
        <div className="flex flex-wrap items-center gap-1.5">
          <Button
            type="button"
            size={touchMode ? 'default' : 'sm'}
            variant={selectedGroupId === 'all' ? 'secondary' : 'ghost'}
            className={cn(touchMode && 'min-h-12 px-4')}
            onClick={() => setSelectedGroupId('all')}
          >
            {t('operator.filterAllGroups')}
          </Button>
          {(groupsQuery.data ?? []).map((group) => (
            <Button
              key={group.id}
              type="button"
              size={touchMode ? 'default' : 'sm'}
              variant={selectedGroupId === group.id ? 'secondary' : 'ghost'}
              className={cn(touchMode && 'min-h-12 px-4')}
              onClick={() => setSelectedGroupId(group.id)}
            >
              <span>{group.name}</span>
              <span className="text-muted-foreground text-xs">
                ({t(`pcClasses.${group.pcClass}`)})
              </span>
            </Button>
          ))}
        </div>

        <div className="flex flex-wrap items-center gap-2">
          <div className="relative min-w-52 flex-1 sm:flex-initial">
            <Search
              className="text-muted-foreground pointer-events-none absolute top-1/2 left-2.5 size-4 -translate-y-1/2"
              aria-hidden="true"
            />
            <Input
              value={searchQuery}
              onChange={(e) => setSearchQuery(e.target.value)}
              placeholder={t('operator.searchPlaceholder')}
              aria-label={t('operator.searchPlaceholder')}
              className={cn('pl-8', touchMode && 'h-12 text-base')}
            />
          </div>

          <Button
            type="button"
            variant="outline"
            size={touchMode ? 'default' : 'sm'}
            className={cn(touchMode && 'min-h-12 px-4')}
            onClick={() => setCommandPaletteOpen(true)}
          >
            <Search className="size-4" aria-hidden="true" />
            <span className="hidden sm:inline">{t('operator.openCommandPalette')}</span>
          </Button>

          <div className="border-border inline-flex rounded-md border p-0.5">
            <Button
              type="button"
              size={touchMode ? 'default' : 'sm'}
              variant={viewMode === 'grid' ? 'secondary' : 'ghost'}
              aria-pressed={viewMode === 'grid'}
              className={cn(touchMode && 'min-h-11 px-3')}
              onClick={() => setViewMode('grid')}
            >
              <LayoutGrid className="size-4" aria-hidden="true" />
              <span className="hidden sm:inline">{t('operator.viewGrid')}</span>
            </Button>
            <Button
              type="button"
              size={touchMode ? 'default' : 'sm'}
              variant={viewMode === 'table' ? 'secondary' : 'ghost'}
              aria-pressed={viewMode === 'table'}
              className={cn(touchMode && 'min-h-11 px-3')}
              onClick={() => setViewMode('table')}
            >
              <Table2 className="size-4" aria-hidden="true" />
              <span className="hidden sm:inline">{t('operator.viewTable')}</span>
            </Button>
          </div>

          <Button
            type="button"
            size={touchMode ? 'default' : 'sm'}
            variant={touchMode ? 'default' : 'outline'}
            aria-pressed={touchMode}
            className={cn(touchMode && 'min-h-12 px-4')}
            onClick={toggleTouchMode}
          >
            <Hand className="size-4" aria-hidden="true" />
            <span>{t('operator.touchMode')}</span>
          </Button>

          <Button
            type="button"
            size={touchMode ? 'default' : 'sm'}
            variant="ghost"
            aria-label={t('operator.shortcutsButton')}
            className={cn(touchMode && 'min-h-12 px-3')}
            onClick={() => setShortcutsHelpOpen(true)}
          >
            <HelpCircle className="size-4" aria-hidden="true" />
          </Button>
        </div>
      </div>

      {/* Main PC Grid or Table */}
      {devicesQuery.isLoading ? (
        <div className="text-muted-foreground py-12 text-center text-sm">{t('loading')}</div>
      ) : filteredViewModels.length === 0 ? (
        <div className="border-border bg-card flex flex-col items-center justify-center rounded-xl border border-dashed py-14 text-center">
          <Monitor className="text-muted-foreground mb-2 size-8" aria-hidden="true" />
          <p className="text-sm font-semibold">{t('operator.card.emptyTitle')}</p>
          <p className="text-muted-foreground mt-1 max-w-md text-xs">{t('operator.card.emptyDesc')}</p>
        </div>
      ) : viewMode === 'grid' ? (
        <div
          data-testid="pc-card-grid"
          data-touch-mode={touchMode ? 'true' : 'false'}
          className={cn(
            'grid gap-3',
            touchMode
              ? 'grid-cols-1 sm:grid-cols-2 lg:grid-cols-3 xl:grid-cols-4'
              : 'grid-cols-1 sm:grid-cols-2 md:grid-cols-3 lg:grid-cols-4 xl:grid-cols-5',
          )}
        >
          {filteredViewModels.map((vm) => (
            <PcCard
              key={vm.device.id}
              vm={vm}
              touchMode={touchMode}
              selected={vm.device.id === selectedDeviceId}
              onSelect={handleSelectDevice}
            />
          ))}
        </div>
      ) : (
        <PcTable
          items={filteredViewModels}
          touchMode={touchMode}
          selectedDeviceId={selectedDeviceId}
          onSelect={handleSelectDevice}
        />
      )}

      <PcActionSheet
        vm={selectedVm}
        availableMoveTargets={availableMoveTargets}
        touchMode={touchMode}
        onClose={() => selectDevice(null)}
      />

      <CommandPaletteDialog
        open={commandPaletteOpen}
        items={allViewModels}
        onOpenChange={setCommandPaletteOpen}
        onSelectDevice={handleSelectDevice}
      />

      <KeyboardShortcutsDialog
        open={shortcutsHelpOpen}
        onOpenChange={setShortcutsHelpOpen}
      />
    </div>
  )
}
