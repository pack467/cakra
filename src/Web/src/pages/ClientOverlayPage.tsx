import { useState } from 'react'
import { useTranslation } from 'react-i18next'
import { BellRing, Clock, Gamepad2, LogOut, Maximize2, Minimize2, ShieldAlert, Wallet } from 'lucide-react'
import { Alert } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { formatDurationHms, formatRupiah, useShellHostBridge } from '@/lib/shell-bridge'

export function ClientOverlayPage() {
  const { t } = useTranslation()
  const bridge = useShellHostBridge('Active')

  const [collapsed, setCollapsed] = useState(false)
  const [confirmLogout, setConfirmLogout] = useState(false)
  const [calledOperator, setCalledOperator] = useState(false)

  // Always show expanded view whenever a critical remaining-time warning is active.
  const isCollapsedView = collapsed && bridge.activeWarning === null

  const toggleCollapsed = (next: boolean) => {
    setCollapsed(next)
    bridge.setOverlayCollapsed(next)
  }

  const handleCallOperator = () => {
    bridge.callOperator()
    setCalledOperator(true)
    window.setTimeout(() => setCalledOperator(false), 10_000)
  }

  const timerText = formatDurationHms(bridge.displaySeconds)
  const balanceText = bridge.balanceRupiah !== null ? formatRupiah(bridge.balanceRupiah) : '—'

  if (isCollapsedView) {
    return (
      <div className="flex min-h-screen items-center justify-between gap-2 bg-slate-950 px-3 py-2 text-slate-50 select-none">
        <div className="flex items-center gap-2">
          <Clock className="h-4 w-4 text-sky-400" />
          <span className="font-mono text-base font-bold tracking-wider" data-testid="overlay-timer">
            {timerText}
          </span>
        </div>
        {bridge.balanceRupiah !== null && (
          <span className="text-xs font-medium text-emerald-400">{balanceText}</span>
        )}
        <Button
          type="button"
          size="sm"
          variant="ghost"
          aria-label={t('client.overlayExpand')}
          onClick={() => toggleCollapsed(false)}
          className="h-7 w-7 p-0 text-slate-300 hover:bg-slate-800 hover:text-white"
        >
          <Maximize2 className="h-4 w-4" />
        </Button>
      </div>
    )
  }

  return (
    <div className="flex min-h-screen flex-col justify-between gap-3 bg-slate-950 p-3 text-slate-50 select-none">
      {/* Header */}
      <div className="flex items-center justify-between gap-2 border-b border-slate-800 pb-2">
        <div className="flex items-center gap-2">
          <Badge variant="default" className="bg-sky-600 text-white">
            {bridge.memberName ?? t('client.overlayGuest')}
          </Badge>
          {bridge.sessionState === 'Offline' && (
            <Badge variant="secondary" className="text-xs">
              {t('client.statusOffline')}
            </Badge>
          )}
        </div>
        <Button
          type="button"
          size="sm"
          variant="ghost"
          aria-label={t('client.overlayCollapse')}
          onClick={() => toggleCollapsed(true)}
          className="h-7 w-7 p-0 text-slate-300 hover:bg-slate-800 hover:text-white"
        >
          <Minimize2 className="h-4 w-4" />
        </Button>
      </div>

      {/* Warnings & Operator Messages */}
      <div className="space-y-2">
        {bridge.activeWarning && (
          <Alert
            className={
              bridge.activeWarning.threshold === 'one_minute'
                ? 'border-red-500 bg-red-950/90 py-2 text-red-100'
                : 'border-amber-500 bg-amber-950/90 py-2 text-amber-100'
            }
          >
            <div className="flex items-center justify-between gap-2 text-xs">
              <div className="flex items-center gap-1.5">
                <ShieldAlert className="h-4 w-4 shrink-0" />
                <span>
                  {bridge.activeWarning.threshold === 'one_minute'
                    ? t('client.overlayWarningOneMinute')
                    : t('client.overlayWarningTenMinutes')}
                </span>
              </div>
              <button
                type="button"
                onClick={bridge.dismissWarning}
                className="underline opacity-80 hover:opacity-100"
              >
                {t('client.dismiss')}
              </button>
            </div>
          </Alert>
        )}

        {bridge.operatorMessage && (
          <Alert className="border-sky-500/70 bg-sky-950/80 py-2 text-sky-100">
            <div className="flex items-center justify-between gap-2 text-xs">
              <span>{bridge.operatorMessage.text}</span>
              <button
                type="button"
                onClick={bridge.dismissOperatorMessage}
                className="underline opacity-80 hover:opacity-100"
              >
                {t('client.dismiss')}
              </button>
            </div>
          </Alert>
        )}
      </div>

      {/* Timer & Balance */}
      <div className="grid grid-cols-2 gap-2">
        <div className="rounded-lg border border-slate-800 bg-slate-900 p-2.5">
          <div className="flex items-center gap-1 text-[11px] text-slate-400">
            <Clock className="h-3.5 w-3.5 text-sky-400" />
            <span>{bridge.isPostpaid ? t('client.overlayElapsed') : t('client.overlayRemaining')}</span>
          </div>
          <div className="mt-1 font-mono text-xl font-bold tracking-wider text-white" data-testid="overlay-timer">
            {timerText}
          </div>
        </div>

        <div className="rounded-lg border border-slate-800 bg-slate-900 p-2.5">
          <div className="flex items-center gap-1 text-[11px] text-slate-400">
            <Wallet className="h-3.5 w-3.5 text-emerald-400" />
            <span>{t('client.overlayBalance')}</span>
          </div>
          <div className="mt-1 text-base font-bold text-emerald-400" data-testid="overlay-balance">
            {balanceText}
          </div>
        </div>
      </div>

      {/* Launcher Placeholder */}
      <div className="rounded-lg border border-slate-800 bg-slate-900/70 p-2.5">
        <div className="flex items-center gap-1.5 text-xs font-semibold text-slate-200">
          <Gamepad2 className="h-3.5 w-3.5 text-indigo-400" />
          <span>{t('client.overlayLauncherTitle')}</span>
        </div>
        <p className="mt-1 text-[11px] text-slate-400">{t('client.overlayLauncherPlaceholder')}</p>
      </div>

      {/* Footer Controls */}
      {confirmLogout ? (
        <div className="rounded-lg border border-red-800/80 bg-red-950/60 p-2">
          <p className="mb-2 text-xs text-red-100">{t('client.overlayLogoutConfirm')}</p>
          <div className="grid grid-cols-2 gap-2">
            <Button
              type="button"
              size="sm"
              variant="destructive"
              onClick={() => {
                setConfirmLogout(false)
                bridge.requestLogout()
              }}
            >
              {t('client.overlayLogoutYes')}
            </Button>
            <Button type="button" size="sm" variant="secondary" onClick={() => setConfirmLogout(false)}>
              {t('client.overlayLogoutCancel')}
            </Button>
          </div>
        </div>
      ) : (
        <div className="grid grid-cols-2 gap-2">
          <Button
            type="button"
            size="sm"
            variant="outline"
            disabled={calledOperator}
            onClick={handleCallOperator}
            className="gap-1.5 border-slate-700 bg-slate-900 text-xs text-slate-100 hover:bg-slate-800"
          >
            <BellRing className="h-3.5 w-3.5" />
            {t('client.callOperator')}
          </Button>
          <Button
            type="button"
            size="sm"
            variant="destructive"
            onClick={() => setConfirmLogout(true)}
            className="gap-1.5 text-xs"
          >
            <LogOut className="h-3.5 w-3.5" />
            {t('client.overlayLogout')}
          </Button>
        </div>
      )}
    </div>
  )
}
