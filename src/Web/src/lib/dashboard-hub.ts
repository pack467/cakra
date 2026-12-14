import { useEffect } from 'react'
import { HubConnectionBuilder, LogLevel } from '@microsoft/signalr'
import { useQueryClient } from '@tanstack/react-query'
import type { DeviceItem, DeviceStatus, SessionStatus } from '@/lib/api'
import { useOperatorStore } from '@/stores/operator-store'

export interface DeviceStatusChangedEvent {
  deviceId: string
  deviceName: string
  status: DeviceStatus
  lastSeenAtUtc: string | null
  occurredAtUtc: string
}

export interface SessionChangedEvent {
  sessionId: string
  deviceId: string
  status: SessionStatus
  occurredAtUtc: string
}

export interface AlertRaisedEvent {
  deviceId: string | null
  severity: string
  kind: string
  detail: string
  occurredAtUtc: string
}

export interface DashboardHubHandlers {
  onDeviceStatusChanged: (event: DeviceStatusChangedEvent) => void
  onSessionChanged: (event: SessionChangedEvent) => void
  onAlertRaised: (event: AlertRaisedEvent) => void
  onReconnecting: () => void
  onReconnected: () => void
  onClosed: () => void
}

export interface DashboardHubClient {
  start(handlers: DashboardHubHandlers): Promise<void>
  stop(): Promise<void>
}

export type DashboardHubClientFactory = () => DashboardHubClient

function createDefaultDashboardHubClient(): DashboardHubClient {
  let connection: ReturnType<HubConnectionBuilder['build']> | null = null

  return {
    async start(handlers) {
      connection = new HubConnectionBuilder()
        .withUrl('/hubs/dashboard')
        .withAutomaticReconnect([0, 2000, 5000, 10000, 30000])
        .configureLogging(import.meta.env.MODE === 'test' ? LogLevel.None : LogLevel.Warning)
        .build()

      connection.on('DeviceStatusChanged', handlers.onDeviceStatusChanged)
      connection.on('SessionChanged', handlers.onSessionChanged)
      connection.on('AlertRaised', handlers.onAlertRaised)
      connection.onreconnecting(() => handlers.onReconnecting())
      connection.onreconnected(() => handlers.onReconnected())
      connection.onclose(() => handlers.onClosed())

      await connection.start()
    },

    async stop() {
      if (connection) {
        const current = connection
        connection = null
        try {
          await current.stop()
        } catch {
          // Ignore stop errors during unmount.
        }
      }
    },
  }
}

let activeHubFactory: DashboardHubClientFactory = createDefaultDashboardHubClient

export function setDashboardHubClientFactory(factory: DashboardHubClientFactory | null): void {
  activeHubFactory = factory ?? createDefaultDashboardHubClient
}

export function useDashboardRealtime(enabled: boolean): void {
  const queryClient = useQueryClient()
  const setRealtimeStatus = useOperatorStore((s) => s.setRealtimeStatus)
  const pushAlert = useOperatorStore((s) => s.pushAlert)

  useEffect(() => {
    if (!enabled) {
      setRealtimeStatus('disconnected')
      return
    }

    let cancelled = false
    const client = activeHubFactory()
    setRealtimeStatus('connecting')

    const handlers: DashboardHubHandlers = {
      onDeviceStatusChanged: (event) => {
        if (cancelled) return
        let foundInCache = false
        queryClient.setQueryData<DeviceItem[]>(['devices'], (prev) => {
          if (!prev) return prev
          return prev.map((device) => {
            if (device.id !== event.deviceId) return device
            foundInCache = true
            return {
              ...device,
              name: event.deviceName || device.name,
              status: event.status,
              lastSeenAt: event.lastSeenAtUtc ?? device.lastSeenAt,
            }
          })
        })
        if (!foundInCache) {
          void queryClient.invalidateQueries({ queryKey: ['devices'] })
        }
      },

      onSessionChanged: () => {
        if (cancelled) return
        void queryClient.invalidateQueries({ queryKey: ['sessions', 'active'] })
        void queryClient.invalidateQueries({ queryKey: ['devices'] })
      },

      onAlertRaised: (event) => {
        if (cancelled) return
        pushAlert({
          deviceId: event.deviceId,
          severity: event.severity,
          kind: event.kind,
          detail: event.detail,
          occurredAtUtc: event.occurredAtUtc,
        })
      },

      onReconnecting: () => {
        if (!cancelled) setRealtimeStatus('reconnecting')
      },

      onReconnected: () => {
        if (cancelled) return
        setRealtimeStatus('connected')
        void queryClient.invalidateQueries({ queryKey: ['devices'] })
        void queryClient.invalidateQueries({ queryKey: ['device-groups'] })
        void queryClient.invalidateQueries({ queryKey: ['sessions', 'active'] })
      },

      onClosed: () => {
        if (!cancelled) setRealtimeStatus('disconnected')
      },
    }

    client
      .start(handlers)
      .then(() => {
        if (!cancelled) {
          setRealtimeStatus('connected')
        }
      })
      .catch(() => {
        if (!cancelled) {
          setRealtimeStatus('disconnected')
        }
      })

    return () => {
      cancelled = true
      void client.stop()
      setRealtimeStatus('disconnected')
    }
  }, [enabled, pushAlert, queryClient, setRealtimeStatus])
}
