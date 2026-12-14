import { useEffect, useMemo, useRef, useState } from 'react'
import { Search } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { PC_STATUS_VISUALS, type PcViewModel } from '@/components/operator/pc-status-meta'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'
import { Input } from '@/components/ui/input'
import { cn } from '@/lib/utils'

interface CommandPaletteDialogProps {
  open: boolean
  items: PcViewModel[]
  onOpenChange: (open: boolean) => void
  onSelectDevice: (deviceId: string) => void
}

export function CommandPaletteDialog({
  open,
  items,
  onOpenChange,
  onSelectDevice,
}: CommandPaletteDialogProps) {
  const { t } = useTranslation()
  const [query, setQuery] = useState('')
  const [highlightedIndex, setHighlightedIndex] = useState(0)
  const inputRef = useRef<HTMLInputElement | null>(null)

  const filtered = useMemo(() => {
    const q = query.trim().toLowerCase()
    if (!q) return items.slice(0, 20)
    return items
      .filter((vm) => {
        const haystacks = [
          vm.device.name,
          vm.device.hostname ?? '',
          vm.device.groupName ?? '',
          vm.session?.memberName ?? '',
          vm.pcNumber !== null ? String(vm.pcNumber) : '',
        ]
        return haystacks.some((h) => h.toLowerCase().includes(q))
      })
      .slice(0, 20)
  }, [items, query])

  const safeIndex = filtered.length > 0 ? Math.min(highlightedIndex, filtered.length - 1) : 0

  useEffect(() => {
    if (open) {
      setTimeout(() => inputRef.current?.focus(), 10)
    }
  }, [open])

  function handleOpenChange(nextOpen: boolean) {
    if (!nextOpen) {
      setQuery('')
      setHighlightedIndex(0)
    }
    onOpenChange(nextOpen)
  }

  function handleKeyDown(event: React.KeyboardEvent<HTMLInputElement>) {
    if (event.key === 'ArrowDown') {
      event.preventDefault()
      setHighlightedIndex((i) => Math.min(Math.max(0, filtered.length - 1), i + 1))
    } else if (event.key === 'ArrowUp') {
      event.preventDefault()
      setHighlightedIndex((i) => Math.max(0, i - 1))
    } else if (event.key === 'Enter' && filtered[safeIndex]) {
      event.preventDefault()
      onSelectDevice(filtered[safeIndex].device.id)
      handleOpenChange(false)
    }
  }

  return (
    <Dialog open={open} onOpenChange={handleOpenChange}>
      <DialogContent className="p-0 sm:max-w-lg">
        <DialogHeader className="border-border border-b px-4 py-3">
          <DialogTitle className="text-base">{t('operator.palette.title')}</DialogTitle>
          <DialogDescription>{t('operator.palette.hint')}</DialogDescription>
        </DialogHeader>

        <div className="px-4 pt-2">
          <div className="relative">
            <Search
              className="text-muted-foreground pointer-events-none absolute top-1/2 left-3 size-4 -translate-y-1/2"
              aria-hidden="true"
            />
            <Input
              ref={inputRef}
              value={query}
              onChange={(e) => {
                setQuery(e.target.value)
                setHighlightedIndex(0)
              }}
              onKeyDown={handleKeyDown}
              placeholder={t('operator.palette.placeholder')}
              aria-label={t('operator.palette.title')}
              className="pl-9"
            />
          </div>
        </div>

        <div className="max-h-72 overflow-y-auto px-2 pb-3">
          {filtered.length === 0 ? (
            <p className="text-muted-foreground py-6 text-center text-sm">
              {t('operator.palette.empty')}
            </p>
          ) : (
            <ul role="listbox" className="flex flex-col gap-1">
              {filtered.map((vm, index) => {
                const visual = PC_STATUS_VISUALS[vm.displayStatus]
                const StatusIcon = visual.Icon
                const active = index === safeIndex
                return (
                  <li key={vm.device.id}>
                    <button
                      type="button"
                      role="option"
                      aria-selected={active}
                      onClick={() => {
                        onSelectDevice(vm.device.id)
                        handleOpenChange(false)
                      }}
                      className={cn(
                        'flex w-full items-center justify-between gap-3 rounded-lg px-3 py-2 text-left text-sm transition-colors',
                        active ? 'bg-accent text-accent-foreground' : 'hover:bg-accent/50',
                      )}
                    >
                      <div className="min-w-0">
                        <p className="truncate font-semibold">{vm.device.name}</p>
                        <p className="text-muted-foreground truncate text-xs">
                          {vm.device.groupName ?? t('operator.card.noGroup')}
                          {vm.session?.memberName ? ` · ${vm.session.memberName}` : ''}
                        </p>
                      </div>
                      <span
                        className={cn(
                          'inline-flex shrink-0 items-center gap-1 rounded-full border px-2 py-0.5 text-xs font-medium',
                          visual.badgeClass,
                        )}
                      >
                        <StatusIcon className="size-3" aria-hidden="true" />
                        <span>{t(visual.labelKey)}</span>
                      </span>
                    </button>
                  </li>
                )
              })}
            </ul>
          )}
        </div>
      </DialogContent>
    </Dialog>
  )
}
