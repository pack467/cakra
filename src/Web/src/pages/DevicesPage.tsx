import { useMemo, useState } from 'react'
import { zodResolver } from '@hookform/resolvers/zod'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Check, Copy, KeyRound, Monitor, Pencil, ShieldOff } from 'lucide-react'
import { useForm } from 'react-hook-form'
import { useTranslation } from 'react-i18next'
import { z } from 'zod'
import { Alert } from '@/components/ui/alert'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import {
  Form,
  FormControl,
  FormField,
  FormItem,
  FormLabel,
  FormMessage,
} from '@/components/ui/form'
import { Input } from '@/components/ui/input'
import { api, type CreatedPairingToken, type DeviceItem } from '@/lib/api'
import { formatApiError } from '@/lib/error-messages'

export function DevicesPage() {
  const { t } = useTranslation()
  const queryClient = useQueryClient()

  const [feedback, setFeedback] = useState<{ kind: 'error' | 'success'; message: string } | null>(
    null,
  )
  const [createdToken, setCreatedToken] = useState<CreatedPairingToken | null>(null)
  const [copiedKey, setCopiedKey] = useState<'code' | 'command' | null>(null)
  const [editingDevice, setEditingDevice] = useState<{
    id: string
    name: string
    groupId: string
  } | null>(null)

  const devicesQuery = useQuery({
    queryKey: ['devices'],
    queryFn: () => api.listDevices(),
  })

  const groupsQuery = useQuery({
    queryKey: ['device-groups'],
    queryFn: () => api.listDeviceGroups(),
  })

  const tokensQuery = useQuery({
    queryKey: ['pairing-tokens'],
    queryFn: () => api.listPairingTokens(),
  })

  const tokenSchema = useMemo(
    () =>
      z.object({
        label: z.string().max(100),
        maxUses: z.number().int().min(1, t('validation.maxUsesRange')).max(500, t('validation.maxUsesRange')),
        expiresInHours: z
          .number()
          .int()
          .min(1, t('validation.expiresHoursRange'))
          .max(168, t('validation.expiresHoursRange')),
        defaultGroupId: z.string(),
      }),
    [t],
  )

  type TokenFormValues = z.infer<typeof tokenSchema>

  const form = useForm<TokenFormValues>({
    resolver: zodResolver(tokenSchema),
    defaultValues: {
      label: '',
      maxUses: 1,
      expiresInHours: 24,
      defaultGroupId: '',
    },
  })

  const createTokenMutation = useMutation({
    mutationFn: (values: TokenFormValues) =>
      api.createPairingToken({
        label: values.label.trim() ? values.label.trim() : null,
        maxUses: values.maxUses,
        expiresInHours: values.expiresInHours,
        defaultGroupId: values.defaultGroupId || null,
      }),
    onSuccess: async (result) => {
      setCreatedToken(result)
      setFeedback(null)
      form.reset({ label: '', maxUses: 1, expiresInHours: 24, defaultGroupId: '' })
      await queryClient.invalidateQueries({ queryKey: ['pairing-tokens'] })
    },
    onError: (error) => {
      setFeedback({ kind: 'error', message: formatApiError(error, t) })
    },
  })

  const revokeTokenMutation = useMutation({
    mutationFn: (id: string) => api.revokePairingToken(id),
    onSuccess: async () => {
      setFeedback({ kind: 'success', message: t('devices.tokenRevokedSuccess') })
      await queryClient.invalidateQueries({ queryKey: ['pairing-tokens'] })
    },
    onError: (error) => {
      setFeedback({ kind: 'error', message: formatApiError(error, t) })
    },
  })

  const updateDeviceMutation = useMutation({
    mutationFn: (payload: { id: string; name: string; groupId: string | null }) =>
      api.updateDevice(payload.id, { name: payload.name, groupId: payload.groupId }),
    onSuccess: async () => {
      setEditingDevice(null)
      setFeedback({ kind: 'success', message: t('devices.deviceUpdatedSuccess') })
      await queryClient.invalidateQueries({ queryKey: ['devices'] })
      await queryClient.invalidateQueries({ queryKey: ['device-groups'] })
    },
    onError: (error) => {
      setFeedback({ kind: 'error', message: formatApiError(error, t) })
    },
  })

  const revokeDeviceMutation = useMutation({
    mutationFn: (id: string) => api.revokeDevice(id),
    onSuccess: async () => {
      setFeedback({ kind: 'success', message: t('devices.deviceRevokedSuccess') })
      await queryClient.invalidateQueries({ queryKey: ['devices'] })
    },
    onError: (error) => {
      setFeedback({ kind: 'error', message: formatApiError(error, t) })
    },
  })

  const serverHost =
    typeof window !== 'undefined' && window.location.host ? window.location.host : 'localhost:5443'
  const installCommand = createdToken
    ? `ClientSetup.msi /qn SERVER=${serverHost} TOKEN=${createdToken.plaintextToken}`
    : ''

  async function copyText(key: 'code' | 'command', value: string) {
    if (!navigator.clipboard) {
      return
    }
    await navigator.clipboard.writeText(value)
    setCopiedKey(key)
    setTimeout(() => setCopiedKey(null), 2000)
  }

  function startEdit(device: DeviceItem) {
    setEditingDevice({
      id: device.id,
      name: device.name,
      groupId: device.groupId ?? '',
    })
  }

  return (
    <div className="grid gap-6">
      <div>
        <h1 className="text-2xl font-semibold tracking-tight">{t('devices.title')}</h1>
        <p className="text-muted-foreground text-sm">{t('devices.subtitle')}</p>
      </div>

      {feedback && (
        <Alert variant={feedback.kind === 'error' ? 'destructive' : 'default'}>
          {feedback.message}
        </Alert>
      )}

      <Card>
        <CardHeader>
          <CardTitle className="flex items-center gap-2 text-base">
            <KeyRound className="size-4" />
            <span>{t('devices.pairingTitle')}</span>
          </CardTitle>
          <CardDescription>{t('devices.pairingSubtitle')}</CardDescription>
        </CardHeader>
        <CardContent className="grid gap-6">
          <Form {...form}>
            <form
              onSubmit={form.handleSubmit((values) => createTokenMutation.mutate(values))}
              className="grid gap-4 md:grid-cols-5 md:items-end"
              noValidate
            >
              <FormField
                control={form.control}
                name="label"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('devices.tokenLabel')}</FormLabel>
                    <FormControl>
                      <Input placeholder={t('devices.tokenLabelPlaceholder')} {...field} />
                    </FormControl>
                    <FormMessage />
                  </FormItem>
                )}
              />

              <FormField
                control={form.control}
                name="maxUses"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('devices.maxUsesLabel')}</FormLabel>
                    <FormControl>
                      <Input
                        type="number"
                        min={1}
                        max={500}
                        value={field.value}
                        onChange={(event) => field.onChange(Number(event.target.value))}
                      />
                    </FormControl>
                    <FormMessage />
                  </FormItem>
                )}
              />

              <FormField
                control={form.control}
                name="expiresInHours"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('devices.expiresHoursLabel')}</FormLabel>
                    <FormControl>
                      <Input
                        type="number"
                        min={1}
                        max={168}
                        value={field.value}
                        onChange={(event) => field.onChange(Number(event.target.value))}
                      />
                    </FormControl>
                    <FormMessage />
                  </FormItem>
                )}
              />

              <FormField
                control={form.control}
                name="defaultGroupId"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('devices.defaultGroupLabel')}</FormLabel>
                    <FormControl>
                      <select
                        className="border-input bg-background focus-visible:outline-ring h-9 w-full rounded-md border px-3 text-sm focus-visible:outline-2 focus-visible:outline-offset-2"
                        value={field.value}
                        onChange={field.onChange}
                        onBlur={field.onBlur}
                        name={field.name}
                      >
                        <option value="">{t('devices.noGroupOption')}</option>
                        {(groupsQuery.data ?? []).map((group) => (
                          <option key={group.id} value={group.id}>
                            {group.name}
                          </option>
                        ))}
                      </select>
                    </FormControl>
                    <FormMessage />
                  </FormItem>
                )}
              />

              <Button type="submit" disabled={createTokenMutation.isPending}>
                {createTokenMutation.isPending
                  ? t('devices.creatingToken')
                  : t('devices.createTokenButton')}
              </Button>
            </form>
          </Form>

          {createdToken && (
            <div className="border-primary/40 bg-muted/40 grid gap-3 rounded-lg border p-4">
              <div className="flex flex-wrap items-center justify-between gap-2">
                <p className="text-sm font-semibold">{t('devices.generatedTitle')}</p>
                <Badge>
                  {createdToken.token.usedCount}/{createdToken.token.maxUses}
                </Badge>
              </div>

              <div className="flex flex-wrap items-center gap-3">
                <code className="bg-background border-border rounded-md border px-4 py-2 font-mono text-3xl font-bold tracking-[0.25em]">
                  {createdToken.plaintextToken}
                </code>
                <Button
                  type="button"
                  variant="outline"
                  size="sm"
                  onClick={() => void copyText('code', createdToken.plaintextToken)}
                >
                  {copiedKey === 'code' ? <Check className="size-3.5" /> : <Copy className="size-3.5" />}
                  <span>{copiedKey === 'code' ? t('devices.copied') : t('devices.copyCode')}</span>
                </Button>
              </div>

              <div className="grid gap-1.5">
                <p className="text-muted-foreground text-xs font-medium">
                  {t('devices.msiCommandLabel')}
                </p>
                <div className="flex flex-wrap items-center gap-2">
                  <code className="bg-background border-border flex-1 break-all rounded-md border px-3 py-2 font-mono text-xs">
                    {installCommand}
                  </code>
                  <Button
                    type="button"
                    variant="outline"
                    size="sm"
                    onClick={() => void copyText('command', installCommand)}
                  >
                    {copiedKey === 'command' ? (
                      <Check className="size-3.5" />
                    ) : (
                      <Copy className="size-3.5" />
                    )}
                    <span>
                      {copiedKey === 'command' ? t('devices.copied') : t('devices.copyCommand')}
                    </span>
                  </Button>
                </div>
              </div>

              <p className="text-muted-foreground text-xs">{t('devices.oneTimeWarning')}</p>
            </div>
          )}

          {(tokensQuery.data ?? []).length > 0 && (
            <div className="grid gap-2">
              <h3 className="text-sm font-semibold">{t('devices.tokensListTitle')}</h3>
              <div className="overflow-x-auto">
                <table className="w-full text-left text-sm">
                  <thead className="border-border text-muted-foreground border-b text-xs uppercase">
                    <tr>
                      <th className="py-2 pr-4 font-medium">{t('devices.colLabel')}</th>
                      <th className="py-2 pr-4 font-medium">{t('devices.colQuota')}</th>
                      <th className="py-2 pr-4 font-medium">{t('devices.colGroup')}</th>
                      <th className="py-2 pr-4 font-medium">{t('devices.colExpires')}</th>
                      <th className="py-2 pr-4 font-medium">{t('devices.colStatus')}</th>
                      <th className="py-2 text-right font-medium">{t('devices.colActions')}</th>
                    </tr>
                  </thead>
                  <tbody className="divide-border divide-y">
                    {(tokensQuery.data ?? []).map((token) => (
                      <tr key={token.id}>
                        <td className="py-2.5 pr-4 font-medium">{token.label || '—'}</td>
                        <td className="py-2.5 pr-4">
                          {token.usedCount}/{token.maxUses}
                        </td>
                        <td className="py-2.5 pr-4">{token.defaultGroupName || '—'}</td>
                        <td className="py-2.5 pr-4 text-xs">
                          {new Date(token.expiresAt).toLocaleString()}
                        </td>
                        <td className="py-2.5 pr-4">
                          <Badge variant={token.status === 'Active' ? 'default' : 'outline'}>
                            {t(`tokenStatus.${token.status}`)}
                          </Badge>
                        </td>
                        <td className="py-2.5 text-right">
                          {token.status === 'Active' && (
                            <Button
                              variant="outline"
                              size="sm"
                              disabled={revokeTokenMutation.isPending}
                              onClick={() => revokeTokenMutation.mutate(token.id)}
                            >
                              {t('devices.revokeToken')}
                            </Button>
                          )}
                        </td>
                      </tr>
                    ))}
                  </tbody>
                </table>
              </div>
            </div>
          )}
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle className="flex items-center gap-2 text-base">
            <Monitor className="size-4" />
            <span>{t('devices.devicesListTitle')}</span>
          </CardTitle>
          <CardDescription>{devicesQuery.data ? `${devicesQuery.data.length}` : ''}</CardDescription>
        </CardHeader>
        <CardContent>
          {devicesQuery.isLoading ? (
            <p className="text-muted-foreground text-sm">{t('loading')}</p>
          ) : devicesQuery.isError ? (
            <Alert variant="destructive">{formatApiError(devicesQuery.error, t)}</Alert>
          ) : (devicesQuery.data ?? []).length === 0 ? (
            <p className="text-muted-foreground text-sm">{t('devices.emptyDevices')}</p>
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full text-left text-sm">
                <thead className="border-border text-muted-foreground border-b text-xs uppercase">
                  <tr>
                    <th className="py-2 pr-4 font-medium">{t('devices.colName')}</th>
                    <th className="py-2 pr-4 font-medium">{t('devices.colMac')}</th>
                    <th className="py-2 pr-4 font-medium">{t('devices.colGroup')}</th>
                    <th className="py-2 pr-4 font-medium">{t('devices.colStatus')}</th>
                    <th className="py-2 pr-4 font-medium">{t('devices.colVersion')}</th>
                    <th className="py-2 pr-4 font-medium">{t('devices.colPairing')}</th>
                    <th className="py-2 text-right font-medium">{t('devices.colActions')}</th>
                  </tr>
                </thead>
                <tbody className="divide-border divide-y">
                  {(devicesQuery.data ?? []).map((device) => {
                    const isEditing = editingDevice?.id === device.id
                    return (
                      <tr key={device.id}>
                        <td className="py-3 pr-4 font-medium">
                          {isEditing ? (
                            <Input
                              aria-label={t('devices.colName')}
                              value={editingDevice.name}
                              onChange={(event) =>
                                setEditingDevice({ ...editingDevice, name: event.target.value })
                              }
                            />
                          ) : (
                            device.name
                          )}
                        </td>
                        <td className="py-3 pr-4">
                          <div className="font-mono text-xs">{device.mac}</div>
                          {device.hostname && (
                            <div className="text-muted-foreground text-xs">{device.hostname}</div>
                          )}
                        </td>
                        <td className="py-3 pr-4">
                          {isEditing ? (
                            <select
                              aria-label={t('devices.colGroup')}
                              className="border-input bg-background h-9 rounded-md border px-2 text-sm"
                              value={editingDevice.groupId}
                              onChange={(event) =>
                                setEditingDevice({ ...editingDevice, groupId: event.target.value })
                              }
                            >
                              <option value="">—</option>
                              {(groupsQuery.data ?? []).map((g) => (
                                <option key={g.id} value={g.id}>
                                  {g.name}
                                </option>
                              ))}
                            </select>
                          ) : (
                            <div className="flex items-center gap-1.5">
                              <span>{device.groupName || '—'}</span>
                              {device.pcClass && (
                                <Badge variant="secondary">{t(`pcClasses.${device.pcClass}`)}</Badge>
                              )}
                            </div>
                          )}
                        </td>
                        <td className="py-3 pr-4">
                          <Badge variant="outline">{t(`deviceStatus.${device.status}`)}</Badge>
                        </td>
                        <td className="py-3 pr-4 text-xs">{device.clientVersion || '—'}</td>
                        <td className="py-3 pr-4">
                          <Badge variant={device.isRevoked ? 'destructive' : 'default'}>
                            {device.isRevoked ? t('devices.revokedBadge') : t('devices.pairedBadge')}
                          </Badge>
                        </td>
                        <td className="py-3 text-right">
                          <div className="flex justify-end gap-2">
                            {isEditing ? (
                              <>
                                <Button
                                  size="sm"
                                  disabled={
                                    !editingDevice.name.trim() || updateDeviceMutation.isPending
                                  }
                                  onClick={() =>
                                    updateDeviceMutation.mutate({
                                      id: device.id,
                                      name: editingDevice.name.trim(),
                                      groupId: editingDevice.groupId || null,
                                    })
                                  }
                                >
                                  {t('devices.save')}
                                </Button>
                                <Button
                                  size="sm"
                                  variant="outline"
                                  onClick={() => setEditingDevice(null)}
                                >
                                  {t('devices.cancel')}
                                </Button>
                              </>
                            ) : (
                              <>
                                <Button
                                  size="sm"
                                  variant="outline"
                                  onClick={() => startEdit(device)}
                                >
                                  <Pencil className="size-3.5" />
                                  <span>{t('devices.edit')}</span>
                                </Button>
                                {!device.isRevoked && (
                                  <Button
                                    size="sm"
                                    variant="destructive"
                                    disabled={revokeDeviceMutation.isPending}
                                    onClick={() => revokeDeviceMutation.mutate(device.id)}
                                  >
                                    <ShieldOff className="size-3.5" />
                                    <span>{t('devices.revokeAccess')}</span>
                                  </Button>
                                )}
                              </>
                            )}
                          </div>
                        </td>
                      </tr>
                    )
                  })}
                </tbody>
              </table>
            </div>
          )}
        </CardContent>
      </Card>
    </div>
  )
}
