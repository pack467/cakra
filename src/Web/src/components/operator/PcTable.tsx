import { PauseCircle, RefreshCw } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { PC_STATUS_VISUALS, type PcViewModel } from '@/components/operator/pc-status-meta'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { formatDurationSeconds, formatRupiah } from '@/lib/formatters'
import { cn } from '@/lib/utils'

interface PcTableProps {
  items: PcViewModel[]
  touchMode: boolean
  selectedDeviceId: string | null
  onSelect: (deviceId: string) => void
}

export function PcTable({ items, touchMode, selectedDeviceId, onSelect }: PcTableProps) {
  const { t } = useTranslation()

  return (
    <div className="border-border bg-card overflow-x-auto rounded-xl border">
      <table className="w-full border-collapse text-left text-sm">
        <thead>
          <tr className="border-border text-muted-foreground border-b text-xs uppercase">
            <th className="px-4 py-3 font-medium">{t('operator.table.colPc')}</th>
            <th className="px-4 py-3 font-medium">{t('operator.table.colGroup')}</th>
            <th className="px-4 py-3 font-medium">{t('operator.table.colStatus')}</th>
            <th className="px-4 py-3 font-medium">{t('operator.table.colUser')}</th>
            <th className="px-4 py-3 font-medium">{t('operator.table.colTimer')}</th>
            <th className="px-4 py-3 font-medium">{t('operator.table.colBilling')}</th>
            <th className="px-4 py-3 text-right font-medium">{t('operator.table.colAction')}</th>
          </tr>
        </thead>
        <tbody className="divide-border divide-y">
          {items.map((vm) => {
            const visual = PC_STATUS_VISUALS[vm.displayStatus]
            const StatusIcon = visual.Icon
            const { device, session } = vm
            const isSelected = selectedDeviceId === device.id

            return (
              <tr
                key={device.id}
                data-testid={`pc-row-${device.id}`}
                data-pc-status={vm.displayStatus}
                onClick={() => onSelect(device.id)}
                className={cn(
                  'hover:bg-accent/50 cursor-pointer transition-colors',
                  isSelected && 'bg-accent/70',
                )}
              >
                <td className={cn('px-4 font-semibold', touchMode ? 'py-4 text-base' : 'py-2.5')}>
                  {device.name}
                </td>
                <td className="text-muted-foreground px-4 py-2.5 text-xs">
                  {device.groupName ?? t('operator.card.noGroup')}
                  {device.pcClass ? ` · ${t(`pcClasses.${device.pcClass}`)}` : ''}
                </td>
                <td className="px-4 py-2.5">
                  <div className="flex flex-wrap items-center gap-1.5">
                    <span
                      className={cn(
                        'inline-flex items-center gap-1 rounded-full border px-2 py-0.5 text-xs font-medium',
                        visual.badgeClass,
                      )}
                    >
                      <StatusIcon className="size-3.5" aria-hidden="true" />
                      <span>{t(visual.labelKey)}</span>
                    </span>
                    {session?.status === 'Paused' && (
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
                </td>
                <td className="px-4 py-2.5 text-sm">
                  {session
                    ? session.memberName || t(`operator.sessionType.${session.type}`)
                    : '—'}
                </td>
                <td className="px-4 py-2.5 font-mono text-sm font-medium tabular-nums">
                  {session
                    ? vm.liveRemainingSeconds !== null
                      ? formatDurationSeconds(vm.liveRemainingSeconds)
                      : formatDurationSeconds(vm.liveElapsedSeconds ?? 0)
                    : '—'}
                </td>
                <td className="px-4 py-2.5 text-sm tabular-nums">
                  {session
                    ? session.type === 'PostpaidGuest'
                      ? formatRupiah(session.estimatedTotal)
                      : formatRupiah(session.walletBalance ?? session.prepaidCredit)
                    : '—'}
                </td>
                <td className="px-4 py-2.5 text-right">
                  <Button
                    type="button"
                    size={touchMode ? 'default' : 'sm'}
                    variant="outline"
                    className={cn(touchMode && 'min-h-12 px-4')}
                    onClick={(e) => {
                      e.stopPropagation()
                      onSelect(device.id)
                    }}
                  >
                    {t('operator.table.openDetail')}
                  </Button>
                </td>
              </tr>
            )
          })}
        </tbody>
      </table>
    </div>
  )
}
