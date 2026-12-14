import { useEffect, useRef, useState } from 'react'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import {
  ArrowRightLeft,
  Lock,
  MessageSquare,
  Pause,
  Play,
  PlusCircle,
  Power,
  RotateCcw,
  Square,
  Unlock,
} from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { ConfirmActionDialog } from '@/components/operator/ConfirmActionDialog'
import { PC_STATUS_VISUALS, type PcViewModel } from '@/components/operator/pc-status-meta'
import { Alert } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Input } from '@/components/ui/input'
import { Label } from '@/components/ui/label'
import {
  Sheet,
  SheetContent,
  SheetDescription,
  SheetHeader,
  SheetTitle,
} from '@/components/ui/sheet'
import { api, type DeviceCommandKind, type SessionType } from '@/lib/api'
import { formatApiError } from '@/lib/error-messages'
import { formatDurationSeconds, formatRupiah } from '@/lib/formatters'
import { cn } from '@/lib/utils'
import { useOperatorStore } from '@/stores/operator-store'

interface PcActionSheetProps {
  vm: PcViewModel | null
  availableMoveTargets: PcViewModel[]
  touchMode: boolean
  onClose: () => void
}

type PendingConfirmAction =
  | { kind: 'endSession' }
  | { kind: 'lockActive' }
  | { kind: 'restart'; delaySeconds: number }
  | { kind: 'shutdown'; delaySeconds: number }

const PREPAID_AMOUNT_PRESETS = [3000, 5000, 10000, 20000]
const PREPAID_DURATION_PRESETS = [30, 60, 120, 180]

export function PcActionSheet({
  vm,
  availableMoveTargets,
  touchMode,
  onClose,
}: PcActionSheetProps) {
  const { t } = useTranslation()
  const queryClient = useQueryClient()
  const sheetFocusIntent = useOperatorStore((s) => s.sheetFocusIntent)
  const clearSheetFocusIntent = useOperatorStore((s) => s.clearSheetFocusIntent)

  const [startMode, setStartMode] = useState<SessionType>('PrepaidGuest')
  const [prepaidUnit, setPrepaidUnit] = useState<'amount' | 'duration'>('amount')
  const [prepaidAmountText, setPrepaidAmountText] = useState('5000')
  const [prepaidMinutesText, setPrepaidMinutesText] = useState('60')
  const [selectedMemberId, setSelectedMemberId] = useState('')

  const [extendUnit, setExtendUnit] = useState<'amount' | 'duration'>('amount')
  const [extendAmountText, setExtendAmountText] = useState('5000')
  const [extendMinutesText, setExtendMinutesText] = useState('60')

  const [moveTargetId, setMoveTargetId] = useState('')
  const [messageText, setMessageText] = useState('')
  const [delaySecondsText, setDelaySecondsText] = useState('10')

  const [feedbackError, setFeedbackError] = useState<string | null>(null)
  const [feedbackSuccess, setFeedbackSuccess] = useState<string | null>(null)
  const [confirmAction, setConfirmAction] = useState<PendingConfirmAction | null>(null)

  const extendInputRef = useRef<HTMLInputElement | null>(null)
  const startAmountInputRef = useRef<HTMLInputElement | null>(null)
  const messageInputRef = useRef<HTMLInputElement | null>(null)

  const membersQuery = useQuery({
    queryKey: ['members'],
    queryFn: () => api.listMembers(),
    enabled: Boolean(vm && !vm.session && startMode === 'Member'),
    staleTime: 15_000,
  })

  const activeMembers = (membersQuery.data ?? []).filter((m) => m.isActive)

  function invalidateOperationalQueries() {
    void queryClient.invalidateQueries({ queryKey: ['sessions', 'active'] })
    void queryClient.invalidateQueries({ queryKey: ['devices'] })
    void queryClient.invalidateQueries({ queryKey: ['members'] })
  }

  const startSessionMutation = useMutation({
    mutationFn: (payload: Parameters<typeof api.startSession>[0]) => api.startSession(payload),
    onSuccess: () => {
      setFeedbackError(null)
      setFeedbackSuccess(t('operator.sheet.sessionStartedSuccess'))
      invalidateOperationalQueries()
    },
    onError: (err) => {
      setFeedbackSuccess(null)
      setFeedbackError(formatApiError(err, t))
    },
  })

  const extendSessionMutation = useMutation({
    mutationFn: (vars: { sessionId: string; additionalAmount?: number; additionalMinutes?: number }) =>
      api.extendSession(vars.sessionId, {
        additionalAmount: vars.additionalAmount ?? null,
        additionalMinutes: vars.additionalMinutes ?? null,
      }),
    onSuccess: () => {
      setFeedbackError(null)
      setFeedbackSuccess(t('operator.sheet.sessionExtendedSuccess'))
      invalidateOperationalQueries()
    },
    onError: (err) => {
      setFeedbackSuccess(null)
      setFeedbackError(formatApiError(err, t))
    },
  })

  const moveSessionMutation = useMutation({
    mutationFn: (vars: { sessionId: string; targetDeviceId: string }) =>
      api.moveSession(vars.sessionId, vars.targetDeviceId),
    onSuccess: () => {
      setFeedbackError(null)
      setFeedbackSuccess(t('operator.sheet.sessionMovedSuccess'))
      setMoveTargetId('')
      invalidateOperationalQueries()
    },
    onError: (err) => {
      setFeedbackSuccess(null)
      setFeedbackError(formatApiError(err, t))
    },
  })

  const pauseResumeMutation = useMutation({
    mutationFn: (vars: { sessionId: string; action: 'pause' | 'resume' }) =>
      vars.action === 'pause'
        ? api.pauseSession(vars.sessionId)
        : api.resumeSession(vars.sessionId),
    onSuccess: (_data, vars) => {
      setFeedbackError(null)
      setFeedbackSuccess(
        vars.action === 'pause'
          ? t('operator.sheet.sessionPausedSuccess')
          : t('operator.sheet.sessionResumedSuccess'),
      )
      invalidateOperationalQueries()
    },
    onError: (err) => {
      setFeedbackSuccess(null)
      setFeedbackError(formatApiError(err, t))
    },
  })

  const endSessionMutation = useMutation({
    mutationFn: (sessionId: string) => api.endSession(sessionId, 'OperatorClosed'),
    onSuccess: (closed) => {
      setConfirmAction(null)
      setFeedbackError(null)
      setFeedbackSuccess(
        t('operator.sheet.sessionEndedSuccess', { charged: formatRupiah(closed.charged) }),
      )
      invalidateOperationalQueries()
    },
    onError: (err) => {
      setConfirmAction(null)
      setFeedbackSuccess(null)
      setFeedbackError(formatApiError(err, t))
    },
  })

  const commandMutation = useMutation({
    mutationFn: (vars: {
      deviceId: string
      kind: DeviceCommandKind
      text?: string
      delaySeconds?: number
    }) =>
      api.sendDeviceCommand(vars.deviceId, vars.kind, {
        text: vars.text,
        delaySeconds: vars.delaySeconds,
      }),
    onSuccess: (result) => {
      setConfirmAction(null)
      setFeedbackError(null)
      if (result.type === 'Message') {
        setMessageText('')
      }
      setFeedbackSuccess(
        t('operator.sheet.commandSuccess', { type: result.type, status: result.status }),
      )
      invalidateOperationalQueries()
    },
    onError: (err) => {
      setConfirmAction(null)
      setFeedbackSuccess(null)
      setFeedbackError(formatApiError(err, t))
    },
  })

  const isBusy =
    startSessionMutation.isPending ||
    extendSessionMutation.isPending ||
    moveSessionMutation.isPending ||
    pauseResumeMutation.isPending ||
    endSessionMutation.isPending ||
    commandMutation.isPending

  useEffect(() => {
    if (!vm || sheetFocusIntent === 'none') return

    const timer = window.setTimeout(() => {
      if (sheetFocusIntent === 'extend') {
        if (vm.session) {
          extendInputRef.current?.focus()
        } else {
          startAmountInputRef.current?.focus()
        }
      } else if (sheetFocusIntent === 'message') {
        messageInputRef.current?.focus()
      } else if (sheetFocusIntent === 'lock') {
        if (vm.session) {
          setConfirmAction({ kind: 'lockActive' })
        } else {
          commandMutation.mutate({ deviceId: vm.device.id, kind: 'lock' })
        }
      }
      clearSheetFocusIntent()
    }, 20)

    return () => window.clearTimeout(timer)
    // eslint-disable-next-line react-hooks/exhaustive-deps
  }, [sheetFocusIntent, vm?.device.id, vm?.session?.id])

  function handleOpenChange(open: boolean) {
    if (!open) {
      setFeedbackError(null)
      setFeedbackSuccess(null)
      setConfirmAction(null)
      onClose()
    }
  }

  function parsePositiveInt(raw: string): number | null {
    const trimmed = raw.trim()
    if (!/^\d+$/.test(trimmed)) return null
    const val = Number.parseInt(trimmed, 10)
    return val > 0 ? val : null
  }

  function parseDelaySeconds(): number | null {
    const trimmed = delaySecondsText.trim()
    if (!/^\d+$/.test(trimmed)) return null
    const val = Number.parseInt(trimmed, 10)
    return val >= 0 && val <= 3600 ? val : null
  }

  function handleStartSession(event: React.FormEvent) {
    event.preventDefault()
    if (!vm) return
    setFeedbackError(null)
    setFeedbackSuccess(null)

    if (startMode === 'PrepaidGuest') {
      if (prepaidUnit === 'amount') {
        const amount = parsePositiveInt(prepaidAmountText)
        if (!amount) {
          setFeedbackError(t('operator.sheet.invalidPositiveNumber'))
          return
        }
        startSessionMutation.mutate({
          deviceId: vm.device.id,
          type: 'PrepaidGuest',
          prepaidAmount: amount,
        })
      } else {
        const minutes = parsePositiveInt(prepaidMinutesText)
        if (!minutes) {
          setFeedbackError(t('operator.sheet.invalidPositiveNumber'))
          return
        }
        startSessionMutation.mutate({
          deviceId: vm.device.id,
          type: 'PrepaidGuest',
          durationMinutes: minutes,
        })
      }
      return
    }

    if (startMode === 'PostpaidGuest') {
      startSessionMutation.mutate({
        deviceId: vm.device.id,
        type: 'PostpaidGuest',
      })
      return
    }

    if (!selectedMemberId) {
      setFeedbackError(t('operator.sheet.memberRequired'))
      return
    }

    startSessionMutation.mutate({
      deviceId: vm.device.id,
      type: 'Member',
      memberId: selectedMemberId,
    })
  }

  function handleExtendSession(event: React.FormEvent) {
    event.preventDefault()
    if (!vm?.session) return
    setFeedbackError(null)
    setFeedbackSuccess(null)

    if (extendUnit === 'amount') {
      const amount = parsePositiveInt(extendAmountText)
      if (!amount) {
        setFeedbackError(t('operator.sheet.invalidPositiveNumber'))
        return
      }
      extendSessionMutation.mutate({ sessionId: vm.session.id, additionalAmount: amount })
    } else {
      const minutes = parsePositiveInt(extendMinutesText)
      if (!minutes) {
        setFeedbackError(t('operator.sheet.invalidPositiveNumber'))
        return
      }
      extendSessionMutation.mutate({ sessionId: vm.session.id, additionalMinutes: minutes })
    }
  }

  function handleMoveSession(event: React.FormEvent) {
    event.preventDefault()
    if (!vm?.session) return
    setFeedbackError(null)
    setFeedbackSuccess(null)

    if (!moveTargetId) {
      setFeedbackError(t('operator.sheet.targetDeviceRequired'))
      return
    }

    moveSessionMutation.mutate({ sessionId: vm.session.id, targetDeviceId: moveTargetId })
  }

  function handleSendMessage(event: React.FormEvent) {
    event.preventDefault()
    if (!vm) return
    setFeedbackError(null)
    setFeedbackSuccess(null)

    const trimmed = messageText.trim()
    if (!trimmed) {
      setFeedbackError(t('operator.sheet.messageRequired'))
      return
    }

    commandMutation.mutate({ deviceId: vm.device.id, kind: 'message', text: trimmed })
  }

  function requestPowerConfirm(kind: 'restart' | 'shutdown') {
    const delay = parseDelaySeconds()
    if (delay === null) {
      setFeedbackError(t('operator.sheet.invalidDelayRange'))
      return
    }
    setFeedbackError(null)
    setConfirmAction({ kind, delaySeconds: delay })
  }

  function executeConfirmedAction() {
    if (!vm || !confirmAction) return
    if (confirmAction.kind === 'endSession' && vm.session) {
      endSessionMutation.mutate(vm.session.id)
    } else if (confirmAction.kind === 'lockActive') {
      commandMutation.mutate({ deviceId: vm.device.id, kind: 'lock' })
    } else if (confirmAction.kind === 'restart') {
      commandMutation.mutate({
        deviceId: vm.device.id,
        kind: 'restart',
        delaySeconds: confirmAction.delaySeconds,
      })
    } else if (confirmAction.kind === 'shutdown') {
      commandMutation.mutate({
        deviceId: vm.device.id,
        kind: 'shutdown',
        delaySeconds: confirmAction.delaySeconds,
      })
    }
  }

  const touchBtnClass = touchMode ? 'min-h-12 text-base' : ''
  const visual = vm ? PC_STATUS_VISUALS[vm.displayStatus] : null
  const StatusIcon = visual?.Icon

  const confirmDialogProps = (() => {
    if (!vm || !confirmAction) {
      return { title: '', description: '', notice: null as string | null }
    }
    if (confirmAction.kind === 'endSession') {
      return {
        title: t('operator.confirm.endSessionTitle', { device: vm.device.name }),
        description: t('operator.confirm.endSessionDesc', {
          estimate: formatRupiah(vm.session?.estimatedTotal ?? 0),
        }),
        notice:
          vm.session?.type === 'PostpaidGuest' ? t('operator.confirm.endPostpaidNotice') : null,
      }
    }
    if (confirmAction.kind === 'lockActive') {
      return {
        title: t('operator.confirm.lockActiveTitle', { device: vm.device.name }),
        description: t('operator.confirm.lockActiveDesc'),
        notice: null,
      }
    }
    if (confirmAction.kind === 'restart') {
      return {
        title: t('operator.confirm.restartTitle', { device: vm.device.name }),
        description: t('operator.confirm.restartDesc', { delay: confirmAction.delaySeconds }),
        notice: null,
      }
    }
    return {
      title: t('operator.confirm.shutdownTitle', { device: vm.device.name }),
      description: t('operator.confirm.shutdownDesc', { delay: confirmAction.delaySeconds }),
      notice: null,
    }
  })()

  return (
    <>
      <Sheet open={Boolean(vm)} onOpenChange={handleOpenChange}>
        <SheetContent>
          {vm && visual && StatusIcon && (
            <>
              <SheetHeader>
                <div className="flex items-center gap-2">
                  <SheetTitle>{vm.device.name}</SheetTitle>
                  <span
                    className={cn(
                      'inline-flex items-center gap-1 rounded-full border px-2 py-0.5 text-xs font-medium',
                      visual.badgeClass,
                    )}
                  >
                    <StatusIcon className="size-3.5" aria-hidden="true" />
                    <span>{t(visual.labelKey)}</span>
                  </span>
                </div>
                <SheetDescription>
                  {vm.device.groupName ?? t('operator.card.noGroup')}
                  {vm.device.pcClass ? ` · ${t(`pcClasses.${vm.device.pcClass}`)}` : ''} ·{' '}
                  {vm.device.mac}
                </SheetDescription>
              </SheetHeader>

              <div className="flex flex-1 flex-col gap-5 overflow-y-auto px-5 py-4">
                {feedbackError && (
                  <Alert variant="destructive" role="alert">
                    {feedbackError}
                  </Alert>
                )}
                {feedbackSuccess && (
                  <Alert role="status" className="border-status-available-border bg-status-available-bg text-foreground">
                    {feedbackSuccess}
                  </Alert>
                )}

                {/* Device Metadata */}
                <section aria-label={t('operator.sheet.deviceInfoTitle')} className="border-border bg-muted/30 grid grid-cols-2 gap-2 rounded-lg border p-3 text-xs">
                  <div>
                    <span className="text-muted-foreground block">{t('operator.sheet.hostname')}</span>
                    <span className="font-medium">{vm.device.hostname ?? '—'}</span>
                  </div>
                  <div>
                    <span className="text-muted-foreground block">{t('operator.sheet.ipAddress')}</span>
                    <span className="font-mono font-medium">{vm.device.ip ?? '—'}</span>
                  </div>
                  <div>
                    <span className="text-muted-foreground block">{t('operator.sheet.clientVersion')}</span>
                    <span className="font-medium">{vm.device.clientVersion ?? '—'}</span>
                  </div>
                  <div>
                    <span className="text-muted-foreground block">{t('operator.sheet.lastSeen')}</span>
                    <span className="font-medium">
                      {vm.device.lastSeenAt ? new Date(vm.device.lastSeenAt).toLocaleTimeString() : '—'}
                    </span>
                  </div>
                </section>

                {/* Session Management */}
                <section aria-label={t('operator.sheet.sessionSectionTitle')} className="flex flex-col gap-3">
                  <h3 className="text-sm font-semibold">{t('operator.sheet.sessionSectionTitle')}</h3>

                  {!vm.session ? (
                    <form
                      onSubmit={handleStartSession}
                      className="border-border flex flex-col gap-3 rounded-lg border p-3.5"
                    >
                      <p className="text-xs font-medium">{t('operator.sheet.startSessionTitle')}</p>

                      <div className="grid grid-cols-3 gap-1.5" role="tablist">
                        {(['PrepaidGuest', 'PostpaidGuest', 'Member'] as SessionType[]).map((mode) => (
                          <Button
                            key={mode}
                            type="button"
                            role="tab"
                            aria-selected={startMode === mode}
                            size="sm"
                            variant={startMode === mode ? 'default' : 'outline'}
                            className={touchBtnClass}
                            onClick={() => {
                              setStartMode(mode)
                              setFeedbackError(null)
                            }}
                          >
                            {mode === 'PrepaidGuest' && t('operator.sheet.modePrepaid')}
                            {mode === 'PostpaidGuest' && t('operator.sheet.modePostpaid')}
                            {mode === 'Member' && t('operator.sheet.modeMember')}
                          </Button>
                        ))}
                      </div>

                      {startMode === 'PrepaidGuest' && (
                        <div className="flex flex-col gap-2.5">
                          <div className="flex gap-2">
                            <Button
                              type="button"
                              size="sm"
                              variant={prepaidUnit === 'amount' ? 'secondary' : 'ghost'}
                              onClick={() => setPrepaidUnit('amount')}
                            >
                              {t('operator.sheet.prepaidByAmount')}
                            </Button>
                            <Button
                              type="button"
                              size="sm"
                              variant={prepaidUnit === 'duration' ? 'secondary' : 'ghost'}
                              onClick={() => setPrepaidUnit('duration')}
                            >
                              {t('operator.sheet.prepaidByDuration')}
                            </Button>
                          </div>

                          {prepaidUnit === 'amount' ? (
                            <>
                              <div className="grid grid-cols-4 gap-1.5">
                                {PREPAID_AMOUNT_PRESETS.map((amt) => (
                                  <Button
                                    key={amt}
                                    type="button"
                                    size="sm"
                                    variant={prepaidAmountText === String(amt) ? 'default' : 'outline'}
                                    onClick={() => setPrepaidAmountText(String(amt))}
                                  >
                                    {amt / 1000}k
                                  </Button>
                                ))}
                              </div>
                              <div className="grid gap-1">
                                <Label htmlFor="start-prepaid-amount">{t('operator.sheet.amountLabel')}</Label>
                                <Input
                                  id="start-prepaid-amount"
                                  ref={startAmountInputRef}
                                  inputMode="numeric"
                                  value={prepaidAmountText}
                                  onChange={(e) => setPrepaidAmountText(e.target.value)}
                                />
                              </div>
                            </>
                          ) : (
                            <>
                              <div className="grid grid-cols-4 gap-1.5">
                                {PREPAID_DURATION_PRESETS.map((mins) => (
                                  <Button
                                    key={mins}
                                    type="button"
                                    size="sm"
                                    variant={prepaidMinutesText === String(mins) ? 'default' : 'outline'}
                                    onClick={() => setPrepaidMinutesText(String(mins))}
                                  >
                                    {mins}m
                                  </Button>
                                ))}
                              </div>
                              <div className="grid gap-1">
                                <Label htmlFor="start-prepaid-duration">{t('operator.sheet.durationLabel')}</Label>
                                <Input
                                  id="start-prepaid-duration"
                                  ref={startAmountInputRef}
                                  inputMode="numeric"
                                  value={prepaidMinutesText}
                                  onChange={(e) => setPrepaidMinutesText(e.target.value)}
                                />
                              </div>
                            </>
                          )}
                        </div>
                      )}

                      {startMode === 'PostpaidGuest' && (
                        <p className="text-muted-foreground text-xs">{t('operator.sheet.postpaidInfo')}</p>
                      )}

                      {startMode === 'Member' && (
                        <div className="grid gap-1.5">
                          <Label htmlFor="start-member-select">{t('operator.sheet.selectMemberLabel')}</Label>
                          {activeMembers.length === 0 ? (
                            <p className="text-muted-foreground text-xs">
                              {t('operator.sheet.noMembersAvailable')}
                            </p>
                          ) : (
                            <select
                              id="start-member-select"
                              aria-label={t('operator.sheet.selectMemberLabel')}
                              value={selectedMemberId}
                              onChange={(e) => setSelectedMemberId(e.target.value)}
                              className="border-input bg-background text-foreground h-10 rounded-md border px-3 text-sm"
                            >
                              <option value="">-- {t('operator.sheet.selectMemberLabel')} --</option>
                              {activeMembers.map((m) => (
                                <option key={m.id} value={m.id}>
                                  {m.name} (@{m.username}) — {formatRupiah(m.balance)}
                                </option>
                              ))}
                            </select>
                          )}
                        </div>
                      )}

                      <Button type="submit" disabled={isBusy} className={touchBtnClass}>
                        <Play className="size-4" aria-hidden="true" />
                        <span>
                          {startSessionMutation.isPending
                            ? t('operator.sheet.starting')
                            : t('operator.sheet.startButton')}
                        </span>
                      </Button>
                    </form>
                  ) : (
                    <div className="flex flex-col gap-3">
                      {/* Active Session Stats */}
                      <div className="border-border bg-muted/30 grid grid-cols-2 gap-2.5 rounded-lg border p-3 text-xs">
                        <div>
                          <span className="text-muted-foreground block">
                            {t(`operator.sessionType.${vm.session.type}`)}
                          </span>
                          <span className="text-sm font-semibold">
                            {vm.session.memberName ?? t(`operator.sessionType.${vm.session.type}`)}
                          </span>
                        </div>
                        <div className="text-right">
                          <Badge variant="outline">
                            {t(`operator.sessionStatus.${vm.session.status}`)}
                          </Badge>
                        </div>
                        <div>
                          <span className="text-muted-foreground block">
                            {vm.liveRemainingSeconds !== null
                              ? t('operator.card.remainingLabel')
                              : t('operator.card.elapsedLabel')}
                          </span>
                          <span className="font-mono text-base font-bold tabular-nums">
                            {vm.liveRemainingSeconds !== null
                              ? formatDurationSeconds(vm.liveRemainingSeconds)
                              : formatDurationSeconds(vm.liveElapsedSeconds ?? 0)}
                          </span>
                        </div>
                        <div className="text-right">
                          <span className="text-muted-foreground block">
                            {vm.session.type === 'PostpaidGuest'
                              ? t('operator.sheet.estimatedCost')
                              : t('operator.sheet.walletBalance')}
                          </span>
                          <span className="text-sm font-semibold tabular-nums">
                            {vm.session.type === 'PostpaidGuest'
                              ? formatRupiah(vm.session.estimatedTotal)
                              : formatRupiah(vm.session.walletBalance ?? vm.session.prepaidCredit)}
                          </span>
                        </div>
                      </div>

                      {/* Extend Session (PrepaidGuest) */}
                      {vm.session.type === 'PrepaidGuest' && (
                        <form
                          onSubmit={handleExtendSession}
                          className="border-border flex flex-col gap-2.5 rounded-lg border p-3"
                        >
                          <div className="flex items-center justify-between">
                            <span className="text-xs font-semibold">{t('operator.sheet.extendTitle')}</span>
                            <div className="flex gap-1">
                              <Button
                                type="button"
                                size="sm"
                                variant={extendUnit === 'amount' ? 'secondary' : 'ghost'}
                                onClick={() => setExtendUnit('amount')}
                              >
                                {t('operator.sheet.prepaidByAmount')}
                              </Button>
                              <Button
                                type="button"
                                size="sm"
                                variant={extendUnit === 'duration' ? 'secondary' : 'ghost'}
                                onClick={() => setExtendUnit('duration')}
                              >
                                {t('operator.sheet.prepaidByDuration')}
                              </Button>
                            </div>
                          </div>

                          <div className="flex gap-2">
                            <Input
                              ref={extendInputRef}
                              aria-label={t('operator.sheet.extendTitle')}
                              inputMode="numeric"
                              value={extendUnit === 'amount' ? extendAmountText : extendMinutesText}
                              onChange={(e) =>
                                extendUnit === 'amount'
                                  ? setExtendAmountText(e.target.value)
                                  : setExtendMinutesText(e.target.value)
                              }
                            />
                            <Button type="submit" disabled={isBusy} className={touchBtnClass}>
                              <PlusCircle className="size-4" aria-hidden="true" />
                              <span>
                                {extendSessionMutation.isPending
                                  ? t('operator.sheet.extending')
                                  : t('operator.sheet.extendButton')}
                              </span>
                            </Button>
                          </div>
                        </form>
                      )}

                      {/* Move Session */}
                      <form
                        onSubmit={handleMoveSession}
                        className="border-border flex flex-col gap-2 rounded-lg border p-3"
                      >
                        <Label htmlFor="move-pc-select" className="text-xs font-semibold">
                          {t('operator.sheet.moveTitle')}
                        </Label>
                        {availableMoveTargets.length === 0 ? (
                          <p className="text-muted-foreground text-xs">
                            {t('operator.sheet.noAvailableMoveTargets')}
                          </p>
                        ) : (
                          <div className="flex gap-2">
                            <select
                              id="move-pc-select"
                              aria-label={t('operator.sheet.moveTitle')}
                              value={moveTargetId}
                              onChange={(e) => setMoveTargetId(e.target.value)}
                              className="border-input bg-background text-foreground h-9 flex-1 rounded-md border px-2.5 text-sm"
                            >
                              <option value="">{t('operator.sheet.moveTargetPlaceholder')}</option>
                              {availableMoveTargets.map((target) => (
                                <option key={target.device.id} value={target.device.id}>
                                  {target.device.name} ({target.device.groupName ?? t('operator.card.noGroup')})
                                </option>
                              ))}
                            </select>
                            <Button type="submit" variant="outline" disabled={isBusy} className={touchBtnClass}>
                              <ArrowRightLeft className="size-4" aria-hidden="true" />
                              <span>
                                {moveSessionMutation.isPending
                                  ? t('operator.sheet.moving')
                                  : t('operator.sheet.moveButton')}
                              </span>
                            </Button>
                          </div>
                        )}
                      </form>

                      {/* Pause / Resume + End Session */}
                      <div className="grid grid-cols-2 gap-2">
                        {vm.session.status === 'Active' && (
                          <Button
                            type="button"
                            variant="outline"
                            disabled={isBusy}
                            className={touchBtnClass}
                            onClick={() =>
                              pauseResumeMutation.mutate({ sessionId: vm.session!.id, action: 'pause' })
                            }
                          >
                            <Pause className="size-4" aria-hidden="true" />
                            <span>{t('operator.sheet.pauseButton')}</span>
                          </Button>
                        )}
                        {vm.session.status === 'Paused' && (
                          <Button
                            type="button"
                            variant="outline"
                            disabled={isBusy}
                            className={touchBtnClass}
                            onClick={() =>
                              pauseResumeMutation.mutate({ sessionId: vm.session!.id, action: 'resume' })
                            }
                          >
                            <Play className="size-4" aria-hidden="true" />
                            <span>{t('operator.sheet.resumeButton')}</span>
                          </Button>
                        )}
                        <Button
                          type="button"
                          variant="destructive"
                          disabled={isBusy}
                          className={cn(touchBtnClass, vm.session.status === 'Recovering' && 'col-span-2')}
                          onClick={() => setConfirmAction({ kind: 'endSession' })}
                        >
                          <Square className="size-4" aria-hidden="true" />
                          <span>{t('operator.sheet.endSessionButton')}</span>
                        </Button>
                      </div>
                    </div>
                  )}
                </section>

                {/* Device Commands */}
                <section aria-label={t('operator.sheet.commandsTitle')} className="border-border flex flex-col gap-3 border-t pt-4">
                  <h3 className="text-sm font-semibold">{t('operator.sheet.commandsTitle')}</h3>

                  <form onSubmit={handleSendMessage} className="flex flex-col gap-2">
                    <Label htmlFor="device-message-input" className="text-xs">
                      {t('operator.sheet.messageLabel')}
                    </Label>
                    <div className="flex gap-2">
                      <Input
                        id="device-message-input"
                        ref={messageInputRef}
                        value={messageText}
                        onChange={(e) => setMessageText(e.target.value)}
                        placeholder={t('operator.sheet.messagePlaceholder')}
                      />
                      <Button type="submit" variant="secondary" disabled={isBusy} className={touchBtnClass}>
                        <MessageSquare className="size-4" aria-hidden="true" />
                        <span>
                          {commandMutation.isPending
                            ? t('operator.sheet.sending')
                            : t('operator.sheet.sendMessageButton')}
                        </span>
                      </Button>
                    </div>
                  </form>

                  <div className="grid grid-cols-2 gap-2">
                    <Button
                      type="button"
                      variant="outline"
                      disabled={isBusy}
                      className={touchBtnClass}
                      onClick={() => {
                        if (vm.session) {
                          setConfirmAction({ kind: 'lockActive' })
                        } else {
                          commandMutation.mutate({ deviceId: vm.device.id, kind: 'lock' })
                        }
                      }}
                    >
                      <Lock className="size-4" aria-hidden="true" />
                      <span>{t('operator.sheet.lockButton')}</span>
                    </Button>
                    <Button
                      type="button"
                      variant="outline"
                      disabled={isBusy}
                      className={touchBtnClass}
                      onClick={() => commandMutation.mutate({ deviceId: vm.device.id, kind: 'unlock' })}
                    >
                      <Unlock className="size-4" aria-hidden="true" />
                      <span>{t('operator.sheet.unlockButton')}</span>
                    </Button>
                  </div>

                  <div className="border-border flex flex-col gap-2 rounded-lg border p-3">
                    <Label htmlFor="power-delay-input" className="text-xs">
                      {t('operator.sheet.delayLabel')}
                    </Label>
                    <Input
                      id="power-delay-input"
                      inputMode="numeric"
                      value={delaySecondsText}
                      onChange={(e) => setDelaySecondsText(e.target.value)}
                    />
                    <div className="grid grid-cols-2 gap-2 pt-1">
                      <Button
                        type="button"
                        variant="outline"
                        disabled={isBusy}
                        className={touchBtnClass}
                        onClick={() => requestPowerConfirm('restart')}
                      >
                        <RotateCcw className="size-4" aria-hidden="true" />
                        <span>{t('operator.sheet.restartButton')}</span>
                      </Button>
                      <Button
                        type="button"
                        variant="destructive"
                        disabled={isBusy}
                        className={touchBtnClass}
                        onClick={() => requestPowerConfirm('shutdown')}
                      >
                        <Power className="size-4" aria-hidden="true" />
                        <span>{t('operator.sheet.shutdownButton')}</span>
                      </Button>
                    </div>
                  </div>
                </section>
              </div>
            </>
          )}
        </SheetContent>
      </Sheet>

      <ConfirmActionDialog
        open={Boolean(confirmAction)}
        title={confirmDialogProps.title}
        description={confirmDialogProps.description}
        notice={confirmDialogProps.notice}
        pending={endSessionMutation.isPending || commandMutation.isPending}
        onConfirm={executeConfirmedAction}
        onOpenChange={(open) => {
          if (!open) setConfirmAction(null)
        }}
      />
    </>
  )
}
