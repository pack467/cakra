import { memo } from 'react'
import { PauseCircle, RefreshCw, User } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { PC_STATUS_VISUALS, type PcViewModel } from '@/components/operator/pc-status-meta'
import { Badge } from '@/components/ui/badge'
import { formatDurationSeconds, formatRupiah } from '@/lib/formatters'
import { cn } from '@/lib/utils'

interface PcCardProps {
  vm: PcViewModel
  touchMode: boolean
  selected: boolean
  onSelect: (deviceId: string) => void
}

export const PcCard = memo(function PcCard({ vm, touchMode, selected, onSelect }: PcCardProps) {
  const { t } = useTranslation()
  const visual = PC_STATUS_VISUALS[vm.displayStatus]
  const StatusIcon = visual.Icon
  const { device, session } = vm

  const userDisplay = session
    ? session.memberName || t(`operator.sessionType.${session.type}`)
    : null

  return (
    <button
      type="button"
      data-testid={`pc-card-${device.id}`}
      data-pc-status={vm.displayStatus}
      onClick={() => onSelect(device.id)}
      aria-label={`${device.name} — ${t(visual.labelKey)}`}
      className={cn(
        'focus-visible:ring-ring flex w-full flex-col justify-between rounded-xl border text-left transition-all focus-visible:ring-2 focus-visible:outline-none',
        visual.cardClass,
        selected && 'ring-primary ring-2 ring-offset-2 ring-offset-background',
        touchMode ? 'min-h-44 gap-3 p-4' : 'min-h-36 gap-2.5 p-3.5',
      )}
    >
      <div className="flex items-start justify-between gap-2">
        <div className="min-w-0">
          <p className={cn('truncate font-semibold tracking-tight', touchMode ? 'text-lg' : 'text-base')}>
            {device.name}
          </p>
          <p className="text-muted-foreground truncate text-xs">
            {device.groupName ?? t('operator.card.noGroup')}
            {device.pcClass ? ` · ${t(`pcClasses.${device.pcClass}`)}` : ''}
          </p>
        </div>

        <span
          className={cn(
            'inline-flex shrink-0 items-center gap-1 rounded-full border px-2 py-0.5 text-xs font-medium',
            visual.badgeClass,
          )}
        >
          <StatusIcon className="size-3.5 shrink-0" aria-hidden="true" />
          <span>{t(visual.labelKey)}</span>
        </span>
      </div>

      <div className="flex flex-col gap-1.5">
        {session ? (
          <>
            <div className="flex flex-wrap items-center gap-1.5">
              <span className="inline-flex min-w-0 items-center gap-1 text-xs font-medium">
                <User className="text-muted-foreground size-3.5 shrink-0" aria-hidden="true" />
                <span className="truncate">{userDisplay}</span>
              </span>
              {session.status === 'Paused' && (
                <Badge variant="outline" className="gap-1 text-[11px]">
                  <PauseCircle className="size-3" aria-hidden="true" />
                  {t('operator.card.pausedBadge')}
                </Badge>
              )}
              {vm.isRecoveringSession && (
                <Badge variant="destructive" className="gap-1 text-[11px]">
                  <RefreshCw className="size-3" aria-hidden="true" />
                  {t('operator.card.recoveringBadge')}
                </Badge>
              )}
            </div>

            <div className="flex items-baseline justify-between gap-2 pt-0.5">
              <div>
                <span className="text-muted-foreground block text-[11px]">
                  {vm.liveRemainingSeconds !== null
                    ? t('operator.card.remainingLabel')
                    : t('operator.card.elapsedLabel')}
                </span>
                <span
                  className={cn(
                    'font-mono font-bold tabular-nums',
                    touchMode ? 'text-xl' : 'text-lg',
                    vm.displayStatus === 'expiring' && 'text-status-expiring',
                  )}
                >
                  {vm.liveRemainingSeconds !== null
                    ? formatDurationSeconds(vm.liveRemainingSeconds)
                    : formatDurationSeconds(vm.liveElapsedSeconds ?? 0)}
                </span>
              </div>

              <div className="text-right">
                <span className="text-muted-foreground block text-[11px]">
                  {session.type === 'PostpaidGuest'
                    ? t('operator.card.estimateLabel')
                    : t('operator.card.balanceLabel')}
                </span>
                <span className="text-xs font-semibold tabular-nums">
                  {session.type === 'PostpaidGuest'
                    ? formatRupiah(session.estimatedTotal)
                    : formatRupiah(session.walletBalance ?? session.prepaidCredit)}
                </span>
              </div>
            </div>
          </>
        ) : (
          <p className="text-muted-foreground text-xs">
            {vm.displayStatus === 'available' && t('operator.card.readyToUse')}
            {vm.displayStatus === 'offline' && t('operator.card.offlineHint')}
            {vm.displayStatus === 'tamper' && t('operator.card.tamperHint')}
            {vm.displayStatus === 'maintenance' && t('operator.card.maintenanceHint')}
          </p>
        )}
      </div>
    </button>
  )
})
