import { create } from 'zustand'
import type { PcDisplayStatus } from '@/lib/formatters'

export type OperatorViewMode = 'grid' | 'table'
export type ThemeMode = 'light' | 'dark'
export type RealtimeConnectionStatus = 'connecting' | 'connected' | 'reconnecting' | 'disconnected'
export type SheetFocusIntent = 'none' | 'extend' | 'message' | 'lock'

export interface OperatorAlertItem {
  id: string
  deviceId: string | null
  severity: string
  kind: string
  detail: string
  occurredAtUtc: string
  read: boolean
}

interface StoredPrefs {
  viewMode: OperatorViewMode
  touchMode: boolean
  theme: ThemeMode
}

const STORAGE_KEY = 'cakra.operator.prefs.v1'
const MAX_ALERTS = 50

function readStoredPrefs(): StoredPrefs {
  try {
    const raw = window.localStorage.getItem(STORAGE_KEY)
    if (raw) {
      const parsed = JSON.parse(raw) as Partial<StoredPrefs>
      return {
        viewMode: parsed.viewMode === 'table' ? 'table' : 'grid',
        touchMode: parsed.touchMode === true,
        theme: parsed.theme === 'dark' ? 'dark' : 'light',
      }
    }
  } catch {
    // Ignore storage failures in private browsing or restricted environments.
  }

  return { viewMode: 'grid', touchMode: false, theme: 'light' }
}

function writeStoredPrefs(prefs: StoredPrefs): void {
  try {
    window.localStorage.setItem(STORAGE_KEY, JSON.stringify(prefs))
  } catch {
    // Ignore storage failures.
  }
}

export function applyThemeToDocument(theme: ThemeMode): void {
  if (typeof document === 'undefined') {
    return
  }
  document.documentElement.classList.toggle('dark', theme === 'dark')
}

interface OperatorStoreState {
  viewMode: OperatorViewMode
  touchMode: boolean
  theme: ThemeMode
  selectedGroupId: string
  statusFilter: PcDisplayStatus | 'all'
  searchQuery: string
  selectedDeviceId: string | null
  sheetFocusIntent: SheetFocusIntent
  commandPaletteOpen: boolean
  shortcutsHelpOpen: boolean
  realtimeStatus: RealtimeConnectionStatus
  alerts: OperatorAlertItem[]
  setViewMode: (mode: OperatorViewMode) => void
  setTouchMode: (enabled: boolean) => void
  toggleTouchMode: () => void
  setTheme: (theme: ThemeMode) => void
  toggleTheme: () => void
  setSelectedGroupId: (groupId: string) => void
  setStatusFilter: (status: PcDisplayStatus | 'all') => void
  setSearchQuery: (query: string) => void
  selectDevice: (deviceId: string | null, intent?: SheetFocusIntent) => void
  clearSheetFocusIntent: () => void
  setCommandPaletteOpen: (open: boolean) => void
  setShortcutsHelpOpen: (open: boolean) => void
  setRealtimeStatus: (status: RealtimeConnectionStatus) => void
  pushAlert: (alert: Omit<OperatorAlertItem, 'id' | 'read'>) => void
  markAlertRead: (alertId: string) => void
  markAllAlertsRead: () => void
  clearAlerts: () => void
  resetTransientState: () => void
}

const initialPrefs = typeof window !== 'undefined' ? readStoredPrefs() : { viewMode: 'grid' as const, touchMode: false, theme: 'light' as const }
if (typeof document !== 'undefined') {
  applyThemeToDocument(initialPrefs.theme)
}

export const useOperatorStore = create<OperatorStoreState>((set, get) => ({
  viewMode: initialPrefs.viewMode,
  touchMode: initialPrefs.touchMode,
  theme: initialPrefs.theme,
  selectedGroupId: 'all',
  statusFilter: 'all',
  searchQuery: '',
  selectedDeviceId: null,
  sheetFocusIntent: 'none',
  commandPaletteOpen: false,
  shortcutsHelpOpen: false,
  realtimeStatus: 'disconnected',
  alerts: [],

  setViewMode: (viewMode) => {
    set({ viewMode })
    writeStoredPrefs({ viewMode, touchMode: get().touchMode, theme: get().theme })
  },

  setTouchMode: (touchMode) => {
    set({ touchMode })
    writeStoredPrefs({ viewMode: get().viewMode, touchMode, theme: get().theme })
  },

  toggleTouchMode: () => {
    const next = !get().touchMode
    set({ touchMode: next })
    writeStoredPrefs({ viewMode: get().viewMode, touchMode: next, theme: get().theme })
  },

  setTheme: (theme) => {
    applyThemeToDocument(theme)
    set({ theme })
    writeStoredPrefs({ viewMode: get().viewMode, touchMode: get().touchMode, theme })
  },

  toggleTheme: () => {
    const next: ThemeMode = get().theme === 'dark' ? 'light' : 'dark'
    applyThemeToDocument(next)
    set({ theme: next })
    writeStoredPrefs({ viewMode: get().viewMode, touchMode: get().touchMode, theme: next })
  },

  setSelectedGroupId: (selectedGroupId) => set({ selectedGroupId }),
  setStatusFilter: (statusFilter) => set({ statusFilter }),
  setSearchQuery: (searchQuery) => set({ searchQuery }),

  selectDevice: (selectedDeviceId, intent = 'none') =>
    set({
      selectedDeviceId,
      sheetFocusIntent: selectedDeviceId ? intent : 'none',
    }),

  clearSheetFocusIntent: () => set({ sheetFocusIntent: 'none' }),
  setCommandPaletteOpen: (commandPaletteOpen) => set({ commandPaletteOpen }),
  setShortcutsHelpOpen: (shortcutsHelpOpen) => set({ shortcutsHelpOpen }),
  setRealtimeStatus: (realtimeStatus) => set({ realtimeStatus }),

  pushAlert: (alert) =>
    set((state) => {
      const item: OperatorAlertItem = {
        ...alert,
        id: `${alert.occurredAtUtc}-${alert.kind}-${alert.deviceId ?? 'global'}-${Math.random().toString(16).slice(2, 8)}`,
        read: false,
      }
      return { alerts: [item, ...state.alerts].slice(0, MAX_ALERTS) }
    }),

  markAlertRead: (alertId) =>
    set((state) => ({
      alerts: state.alerts.map((a) => (a.id === alertId ? { ...a, read: true } : a)),
    })),

  markAllAlertsRead: () =>
    set((state) => ({
      alerts: state.alerts.map((a) => (a.read ? a : { ...a, read: true })),
    })),

  clearAlerts: () => set({ alerts: [] }),

  resetTransientState: () =>
    set({
      selectedGroupId: 'all',
      statusFilter: 'all',
      searchQuery: '',
      selectedDeviceId: null,
      sheetFocusIntent: 'none',
      commandPaletteOpen: false,
      shortcutsHelpOpen: false,
      realtimeStatus: 'disconnected',
      alerts: [],
    }),
}))
