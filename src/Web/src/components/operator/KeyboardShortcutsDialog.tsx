import { Keyboard } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import {
  Dialog,
  DialogContent,
  DialogDescription,
  DialogHeader,
  DialogTitle,
} from '@/components/ui/dialog'

interface KeyboardShortcutsDialogProps {
  open: boolean
  onOpenChange: (open: boolean) => void
}

export function KeyboardShortcutsDialog({ open, onOpenChange }: KeyboardShortcutsDialogProps) {
  const { t } = useTranslation()

  const rows = [
    { key: t('operator.shortcuts.digitEnterKey'), desc: t('operator.shortcuts.digitEnterDesc') },
    { key: t('operator.shortcuts.ctrlKKey'), desc: t('operator.shortcuts.ctrlKDesc') },
    { key: t('operator.shortcuts.tKey'), desc: t('operator.shortcuts.tDesc') },
    { key: t('operator.shortcuts.mKey'), desc: t('operator.shortcuts.mDesc') },
    { key: t('operator.shortcuts.lKey'), desc: t('operator.shortcuts.lDesc') },
    { key: t('operator.shortcuts.helpKey'), desc: t('operator.shortcuts.helpDesc') },
  ]

  return (
    <Dialog open={open} onOpenChange={onOpenChange}>
      <DialogContent>
        <DialogHeader>
          <DialogTitle className="flex items-center gap-2">
            <Keyboard className="size-5" aria-hidden="true" />
            <span>{t('operator.shortcuts.title')}</span>
          </DialogTitle>
          <DialogDescription>{t('operator.shortcuts.subtitle')}</DialogDescription>
        </DialogHeader>

        <ul className="divide-border divide-y text-sm">
          {rows.map((row) => (
            <li key={row.key} className="flex items-center justify-between gap-4 py-2.5">
              <span className="text-muted-foreground">{row.desc}</span>
              <kbd className="bg-muted text-foreground border-border shrink-0 rounded-md border px-2 py-1 font-mono text-xs font-semibold">
                {row.key}
              </kbd>
            </li>
          ))}
        </ul>
      </DialogContent>
    </Dialog>
  )
}
