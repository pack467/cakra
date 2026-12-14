import { Home, Layers, LogOut, Monitor, ShieldCheck, Users } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { NavLink, Outlet } from 'react-router'
import { LanguageSwitcher } from '@/components/LanguageSwitcher'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { useAuth } from '@/lib/auth-context'
import { cn } from '@/lib/utils'

export function DashboardLayout() {
  const { t } = useTranslation()
  const { publicInfo, user, logout } = useAuth()

  const canManage = user?.role === 'Admin' || user?.role === 'Owner'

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

  return (
    <div className="bg-background text-foreground flex min-h-dvh">
      <aside className="bg-sidebar text-sidebar-foreground border-sidebar-border flex w-60 shrink-0 flex-col border-r">
        <div className="border-sidebar-border flex h-14 items-center gap-2.5 border-b px-4">
          <div className="bg-primary text-primary-foreground flex size-8 items-center justify-center rounded-lg">
            <Monitor className="size-4" />
          </div>
          <div className="min-w-0">
            <p className="truncate text-sm font-semibold leading-tight">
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
        <header className="border-border bg-card flex h-14 items-center justify-between gap-4 border-b px-6">
          <span className="text-sm font-semibold">{t('appTitle')}</span>
          <div className="flex items-center gap-3">
            {user && (
              <div className="flex items-center gap-2 text-sm">
                <span className="font-medium">{user.username}</span>
                <Badge variant="secondary">{t(`roles.${user.role}`)}</Badge>
              </div>
            )}
            <LanguageSwitcher />
            <Button variant="outline" size="sm" onClick={() => void logout()}>
              <LogOut className="size-3.5" />
              <span>{t('nav.logout')}</span>
            </Button>
          </div>
        </header>

        <main className="flex-1 p-6">
          <Outlet />
        </main>
      </div>
    </div>
  )
}
