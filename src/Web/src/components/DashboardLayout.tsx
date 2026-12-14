import { useEffect, useRef, useState } from 'react'
import {
  AlertTriangle,
  Bell,
  Clock,
  HelpCircle,
  Home,
  Layers,
  LogOut,
  Monitor,
  Moon,
  ShieldCheck,
  Sun,
  Users,
  Wallet,
  Wifi,
  WifiOff,
} from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { NavLink, Outlet, useLocation, useNavigate } from 'react-router'
import { LanguageSwitcher } from '@/components/LanguageSwitcher'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { useAuth } from '@/lib/auth-context'
import { useDashboardRealtime } from '@/lib/dashboard-hub'
import { cn } from '@/lib/utils'
import { useOperatorStore } from '@/stores/operator-store'

export function DashboardLayout() {
  const { t } = useTranslation()
  const { publicInfo, user, logout } = useAuth()
  const navigate = useNavigate()
  const location = useLocation()

  useDashboardRealtime(Boolean(user))

  const theme = useOperatorStore((s) => s.theme)
  const toggleTheme = useOperatorStore((s) => s.toggleTheme)
  const realtimeStatus = useOperatorStore((s) => s.realtimeStatus)
  const alerts = useOperatorStore((s) => s.alerts)
  const markAlertRead = useOperatorStore((s) => s.markAlertRead)
  const markAllAlertsRead = useOperatorStore((s) => s.markAllAlertsRead)
  const clearAlerts = useOperatorStore((s) => s.clearAlerts)
  const selectDevice = useOperatorStore((s) => s.selectDevice)
  const setShortcutsHelpOpen = useOperatorStore((s) => s.setShortcutsHelpOpen)

  const [alertsOpen, setAlertsOpen] = useState(false)
  const alertsRef = useRef<HTMLDivElement | null>(null)

  const unreadCount = alerts.filter((a) => !a.read).length
  const canManage = user?.role === 'Admin' || user?.role === 'Owner'

  useEffect(() => {
    if (!alertsOpen) return
    function handleOutsideClick(event: MouseEvent) {
      if (alertsRef.current && !alertsRef.current.contains(event.target as Node)) {
        setAlertsOpen(false)
      }
    }
    document.addEventListener('mousedown', handleOutsideClick)
    return () => document.removeEventListener('mousedown', handleOutsideClick)
  }, [alertsOpen])

  const navItems = [
    { to: '/', label: t('nav.home'), icon: Home, visible: true, end: true },
    { to: '/devices', label: t('nav.devices'), icon: Monitor, visible: canManage, end: false },
    {
      to: '/device-groups',
      label: t('nav.deviceGroups'),
      icon: Layers,
      visible: canManage,
      end: false,
    },
    { to: '/users', label: t('nav.users'), icon: Users, visible: canManage, end: false },
    { to: '/setup-2fa', label: t('nav.twoFactor'), icon: ShieldCheck, visible: true, end: false },
  ]

  const realtimeBadge = {
    connected: {
      label: t('operator.realtimeConnected'),
      dotClass: 'bg-status-available',
      textClass: 'text-status-available',
      Icon: Wifi,
    },
    connecting: {
      label: t('operator.realtimeConnecting'),
      dotClass: 'bg-status-expiring animate-pulse',
      textClass: 'text-status-expiring',
      Icon: Wifi,
    },
    reconnecting: {
      label: t('operator.realtimeReconnecting'),
      dotClass: 'bg-status-expiring animate-pulse',
      textClass: 'text-status-expiring',
      Icon: Wifi,
    },
    disconnected: {
      label: t('operator.realtimeDisconnected'),
      dotClass: 'bg-status-tamper',
      textClass: 'text-status-tamper',
      Icon: WifiOff,
    },
  }[realtimeStatus]

  const RealtimeIcon = realtimeBadge.Icon

  function handleOpenAlertDevice(alertId: string, deviceId: string | null) {
    markAlertRead(alertId)
    setAlertsOpen(false)
    if (deviceId) {
      if (location.pathname !== '/') {
        void navigate('/')
      }
      selectDevice(deviceId)
    }
  }

  return (
    <div className="bg-background text-foreground flex min-h-dvh">
      <aside className="bg-sidebar text-sidebar-foreground border-sidebar-border hidden w-56 shrink-0 flex-col border-r md:flex">
        <div className="border-sidebar-border flex h-14 items-center gap-2.5 border-b px-4">
          <div className="bg-primary text-primary-foreground flex size-8 items-center justify-center rounded-lg">
            <Monitor className="size-4" />
          </div>
          <div className="min-w-0">
            <p className="truncate text-sm leading-tight font-semibold">
              {publicInfo?.cafeName ?? t('appTitle')}
            </p>
            <p className="text-muted-foreground truncate text-xs">
              v{publicInfo?.version ?? '1.0.0'}
            </p>
          </div>
        </div>

        <nav aria-label="Sidebar" className="flex flex-1 flex-col gap-1 p-3">
          {navItems
            .filter((item) => item.visible)
            .map((item) => {
              const Icon = item.icon
              return (
                <NavLink
                  key={item.to}
                  to={item.to}
                  end={item.end}
                  className={({ isActive }) =>
                    cn(
                      'flex items-center gap-2.5 rounded-md px-3 py-2 text-sm font-medium transition-colors',
                      isActive
                        ? 'bg-sidebar-accent text-sidebar-accent-foreground'
                        : 'text-muted-foreground hover:bg-sidebar-accent/60 hover:text-sidebar-foreground',
                    )
                  }
                >
                  <Icon className="size-4" />
                  <span>{item.label}</span>
                </NavLink>
              )
            })}
        </nav>
      </aside>

      <div className="flex min-w-0 flex-1 flex-col">
        <header className="border-border bg-card flex h-14 flex-wrap items-center justify-between gap-2 border-b px-4 lg:px-6">
          <div className="flex items-center gap-2.5">
            <span className="text-sm font-semibold">{t('appTitle')}</span>
            <div
              data-testid="realtime-status-badge"
              className="border-border bg-muted/50 inline-flex items-center gap-1.5 rounded-full border px-2.5 py-0.5 text-xs font-medium"
            >
              <span className={cn('size-2 rounded-full', realtimeBadge.dotClass)} aria-hidden="true" />
              <RealtimeIcon className={cn('size-3', realtimeBadge.textClass)} aria-hidden="true" />
              <span className={realtimeBadge.textClass}>{realtimeBadge.label}</span>
            </div>
            <div className="text-muted-foreground hidden items-center gap-2 text-xs xl:flex">
              <span className="border-border inline-flex items-center gap-1 rounded-md border px-2 py-0.5">
                <Clock className="size-3" aria-hidden="true" />
                {t('operator.shiftPlaceholder')}
              </span>
              <span className="border-border inline-flex items-center gap-1 rounded-md border px-2 py-0.5">
                <Wallet className="size-3" aria-hidden="true" />
                {t('operator.cashPlaceholder')}
              </span>
            </div>
          </div>

          <div className="flex items-center gap-2">
            <Button
              type="button"
              variant="ghost"
              size="sm"
              aria-label={t('operator.shortcutsButton')}
              onClick={() => setShortcutsHelpOpen(true)}
              className="hidden sm:inline-flex"
            >
              <HelpCircle className="size-4" aria-hidden="true" />
              <span className="sr-only lg:not-sr-only lg:text-xs">?</span>
            </Button>

            <div className="relative" ref={alertsRef}>
              <Button
                type="button"
                variant="outline"
                size="sm"
                aria-label={t('operator.notificationsLabel')}
                aria-expanded={alertsOpen}
                onClick={() => setAlertsOpen((v) => !v)}
                className="relative"
              >
                <Bell className="size-4" aria-hidden="true" />
                {unreadCount > 0 && (
                  <span
                    data-testid="alerts-unread-badge"
                    className="bg-status-tamper absolute -top-1.5 -right-1.5 flex min-w-5 items-center justify-center rounded-full px-1 text-[10px] font-bold text-white"
                  >
                    {unreadCount}
                  </span>
                )}
              </Button>

              {alertsOpen && (
                <div
                  role="region"
                  aria-label={t('operator.notificationsTitle')}
                  className="bg-popover text-popover-foreground border-border absolute right-0 z-50 mt-2 w-80 rounded-lg border shadow-xl sm:w-96"
                >
                  <div className="border-border flex items-center justify-between border-b px-3 py-2">
                    <span className="text-sm font-semibold">{t('operator.notificationsTitle')}</span>
                    <div className="flex items-center gap-1">
                      {unreadCount > 0 && (
                        <Button type="button" variant="ghost" size="sm" onClick={markAllAlertsRead}>
                          {t('operator.markAllRead')}
                        </Button>
                      )}
                      {alerts.length > 0 && (
                        <Button type="button" variant="ghost" size="sm" onClick={clearAlerts}>
                          {t('operator.clearAlerts')}
                        </Button>
                      )}
                    </div>
                  </div>
                  <div className="max-h-80 overflow-y-auto p-2">
                    {alerts.length === 0 ? (
                      <p className="text-muted-foreground py-6 text-center text-xs">
                        {t('operator.notificationsEmpty')}
                      </p>
                    ) : (
                      <ul className="flex flex-col gap-1.5">
                        {alerts.map((alert) => (
                          <li
                            key={alert.id}
                            className={cn(
                              'border-border flex flex-col gap-1 rounded-md border p-2.5 text-xs',
                              !alert.read && 'bg-accent/50',
                            )}
                          >
                            <div className="flex items-center justify-between gap-2">
                              <span className="inline-flex items-center gap-1 font-semibold">
                                <AlertTriangle
                                  className={cn(
                                    'size-3.5',
                                    alert.severity === 'Critical'
                                      ? 'text-status-tamper'
                                      : 'text-status-expiring',
                                  )}
                                  aria-hidden="true"
                                />
                                {alert.kind}
                              </span>
                              <Badge variant={alert.severity === 'Critical' ? 'destructive' : 'secondary'}>
                                {alert.severity}
                              </Badge>
                            </div>
                            <p className="text-muted-foreground break-words">{alert.detail}</p>
                            {alert.deviceId && (
                              <div className="flex justify-end">
                                <Button
                                  type="button"
                                  size="sm"
                                  variant="outline"
                                  onClick={() => handleOpenAlertDevice(alert.id, alert.deviceId)}
                                >
                                  {t('operator.openPcFromAlert')}
                                </Button>
                              </div>
                            )}
                          </li>
                        ))}
                      </ul>
                    )}
                  </div>
                </div>
              )}
            </div>

            <Button
              type="button"
              variant="outline"
              size="sm"
              aria-label={t('operator.toggleThemeLabel')}
              onClick={toggleTheme}
            >
              {theme === 'dark' ? (
                <Sun className="size-4" aria-hidden="true" />
              ) : (
                <Moon className="size-4" aria-hidden="true" />
              )}
            </Button>

            {user && (
              <div className="hidden items-center gap-1.5 text-sm sm:flex">
                <span className="font-medium">{user.username}</span>
                <Badge variant="secondary">{t(`roles.${user.role}`)}</Badge>
              </div>
            )}
            <LanguageSwitcher />
            <Button variant="outline" size="sm" onClick={() => void logout()}>
              <LogOut className="size-3.5" />
              <span className="hidden sm:inline">{t('nav.logout')}</span>
            </Button>
          </div>
        </header>

        <main className="flex-1 p-4 lg:p-6">
          <Outlet />
        </main>
      </div>
    </div>
  )
}
