import { useMemo, useState } from 'react'
import { zodResolver } from '@hookform/resolvers/zod'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { Layers, Pencil, Trash2 } from 'lucide-react'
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
import { api, type DeviceGroupItem, type PcClass } from '@/lib/api'
import { formatApiError } from '@/lib/error-messages'

const PC_CLASSES: PcClass[] = ['Regular', 'VIP', 'Console']

export function DeviceGroupsPage() {
  const { t } = useTranslation()
  const queryClient = useQueryClient()

  const [editingGroupId, setEditingGroupId] = useState<string | null>(null)
  const [feedback, setFeedback] = useState<{ kind: 'error' | 'success'; message: string } | null>(
    null,
  )

  const groupsQuery = useQuery({
    queryKey: ['device-groups'],
    queryFn: () => api.listDeviceGroups(),
  })

  const profilesQuery = useQuery({
    queryKey: ['pricing-profiles'],
    queryFn: () => api.listPricingProfiles(),
  })

  const policiesQuery = useQuery({
    queryKey: ['policies'],
    queryFn: () => api.listPolicies(),
  })

  const schema = useMemo(
    () =>
      z.object({
        name: z.string().trim().min(1, t('validation.groupNameRequired')).max(100),
        pcClass: z.enum(['Regular', 'VIP', 'Console']),
        pricingProfileId: z.string(),
        policyId: z.string(),
      }),
    [t],
  )

  type GroupFormValues = z.infer<typeof schema>

  const form = useForm<GroupFormValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      name: '',
      pcClass: 'Regular',
      pricingProfileId: '',
      policyId: '',
    },
  })

  const createMutation = useMutation({
    mutationFn: (values: GroupFormValues) =>
      api.createDeviceGroup({
        name: values.name.trim(),
        pcClass: values.pcClass,
        pricingProfileId: values.pricingProfileId || null,
        policyId: values.policyId || null,
      }),
    onSuccess: async () => {
      form.reset({ name: '', pcClass: 'Regular', pricingProfileId: '', policyId: '' })
      setFeedback({ kind: 'success', message: t('deviceGroups.createdSuccess') })
      await queryClient.invalidateQueries({ queryKey: ['device-groups'] })
    },
    onError: (error) => {
      setFeedback({ kind: 'error', message: formatApiError(error, t) })
    },
  })

  const updateMutation = useMutation({
    mutationFn: (payload: { id: string; values: GroupFormValues }) =>
      api.updateDeviceGroup(payload.id, {
        name: payload.values.name.trim(),
        pcClass: payload.values.pcClass,
        pricingProfileId: payload.values.pricingProfileId || null,
        policyId: payload.values.policyId || null,
      }),
    onSuccess: async () => {
      setEditingGroupId(null)
      form.reset({ name: '', pcClass: 'Regular', pricingProfileId: '', policyId: '' })
      setFeedback({ kind: 'success', message: t('deviceGroups.updatedSuccess') })
      await queryClient.invalidateQueries({ queryKey: ['device-groups'] })
      await queryClient.invalidateQueries({ queryKey: ['devices'] })
    },
    onError: (error) => {
      setFeedback({ kind: 'error', message: formatApiError(error, t) })
    },
  })

  const deleteMutation = useMutation({
    mutationFn: (id: string) => api.deleteDeviceGroup(id),
    onSuccess: async () => {
      setFeedback({ kind: 'success', message: t('deviceGroups.deletedSuccess') })
      await queryClient.invalidateQueries({ queryKey: ['device-groups'] })
    },
    onError: (error) => {
      setFeedback({ kind: 'error', message: formatApiError(error, t) })
    },
  })

  function startEdit(group: DeviceGroupItem) {
    setFeedback(null)
    setEditingGroupId(group.id)
    form.reset({
      name: group.name,
      pcClass: group.pcClass,
      pricingProfileId: group.pricingProfileId ?? '',
      policyId: group.policyId ?? '',
    })
  }

  function cancelEdit() {
    setEditingGroupId(null)
    form.reset({ name: '', pcClass: 'Regular', pricingProfileId: '', policyId: '' })
  }

  function onSubmit(values: GroupFormValues) {
    setFeedback(null)
    if (editingGroupId) {
      updateMutation.mutate({ id: editingGroupId, values })
    } else {
      createMutation.mutate(values)
    }
  }

  const isSaving = createMutation.isPending || updateMutation.isPending

  return (
    <div className="grid gap-6">
      <div>
        <h1 className="text-2xl font-semibold tracking-tight">{t('deviceGroups.title')}</h1>
        <p className="text-muted-foreground text-sm">{t('deviceGroups.subtitle')}</p>
      </div>

      {feedback && (
        <Alert variant={feedback.kind === 'error' ? 'destructive' : 'default'}>
          {feedback.message}
        </Alert>
      )}

      <Card>
        <CardHeader>
          <CardTitle className="flex items-center gap-2 text-base">
            <Layers className="size-4" />
            <span>
              {editingGroupId ? t('deviceGroups.editTitle') : t('deviceGroups.addTitle')}
            </span>
          </CardTitle>
        </CardHeader>
        <CardContent>
          <Form {...form}>
            <form
              onSubmit={form.handleSubmit(onSubmit)}
              className="grid gap-4 md:grid-cols-5 md:items-end"
              noValidate
            >
              <FormField
                control={form.control}
                name="name"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('deviceGroups.nameLabel')}</FormLabel>
                    <FormControl>
                      <Input placeholder={t('deviceGroups.namePlaceholder')} {...field} />
                    </FormControl>
                    <FormMessage />
                  </FormItem>
                )}
              />

              <FormField
                control={form.control}
                name="pcClass"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('deviceGroups.pcClassLabel')}</FormLabel>
                    <FormControl>
                      <select
                        className="border-input bg-background focus-visible:outline-ring h-9 w-full rounded-md border px-3 text-sm focus-visible:outline-2 focus-visible:outline-offset-2"
                        value={field.value}
                        onChange={field.onChange}
                        onBlur={field.onBlur}
                        name={field.name}
                      >
                        {PC_CLASSES.map((pcClass) => (
                          <option key={pcClass} value={pcClass}>
                            {t(`pcClasses.${pcClass}`)}
                          </option>
                        ))}
                      </select>
                    </FormControl>
                    <FormMessage />
                  </FormItem>
                )}
              />

              <FormField
                control={form.control}
                name="pricingProfileId"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('deviceGroups.pricingProfileLabel')}</FormLabel>
                    <FormControl>
                      <select
                        className="border-input bg-background focus-visible:outline-ring h-9 w-full rounded-md border px-3 text-sm focus-visible:outline-2 focus-visible:outline-offset-2"
                        value={field.value}
                        onChange={field.onChange}
                        onBlur={field.onBlur}
                        name={field.name}
                      >
                        <option value="">{t('deviceGroups.noneOption')}</option>
                        {(profilesQuery.data ?? []).map((profile) => (
                          <option key={profile.id} value={profile.id}>
                            {profile.name}
                          </option>
                        ))}
                      </select>
                    </FormControl>
                    <FormMessage />
                  </FormItem>
                )}
              />

              <FormField
                control={form.control}
                name="policyId"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('deviceGroups.policyLabel')}</FormLabel>
                    <FormControl>
                      <select
                        className="border-input bg-background focus-visible:outline-ring h-9 w-full rounded-md border px-3 text-sm focus-visible:outline-2 focus-visible:outline-offset-2"
                        value={field.value}
                        onChange={field.onChange}
                        onBlur={field.onBlur}
                        name={field.name}
                      >
                        <option value="">{t('deviceGroups.noneOption')}</option>
                        {(policiesQuery.data ?? []).map((policy) => (
                          <option key={policy.id} value={policy.id}>
                            {policy.name}
                          </option>
                        ))}
                      </select>
                    </FormControl>
                    <FormMessage />
                  </FormItem>
                )}
              />

              <div className="flex gap-2">
                <Button type="submit" disabled={isSaving} className="flex-1">
                  {editingGroupId ? t('deviceGroups.saveButton') : t('deviceGroups.createButton')}
                </Button>
                {editingGroupId && (
                  <Button type="button" variant="outline" onClick={cancelEdit}>
                    {t('deviceGroups.cancelEdit')}
                  </Button>
                )}
              </div>
            </form>
          </Form>
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle className="text-base">{t('deviceGroups.listTitle')}</CardTitle>
          <CardDescription>{groupsQuery.data ? `${groupsQuery.data.length}` : ''}</CardDescription>
        </CardHeader>
        <CardContent>
          {groupsQuery.isLoading ? (
            <p className="text-muted-foreground text-sm">{t('loading')}</p>
          ) : groupsQuery.isError ? (
            <Alert variant="destructive">{formatApiError(groupsQuery.error, t)}</Alert>
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full text-left text-sm">
                <thead className="border-border text-muted-foreground border-b text-xs uppercase">
                  <tr>
                    <th className="py-2 pr-4 font-medium">{t('deviceGroups.colName')}</th>
                    <th className="py-2 pr-4 font-medium">{t('deviceGroups.colClass')}</th>
                    <th className="py-2 pr-4 font-medium">{t('deviceGroups.colPricing')}</th>
                    <th className="py-2 pr-4 font-medium">{t('deviceGroups.colPolicy')}</th>
                    <th className="py-2 pr-4 font-medium">{t('deviceGroups.colDevices')}</th>
                    <th className="py-2 text-right font-medium">{t('deviceGroups.colActions')}</th>
                  </tr>
                </thead>
                <tbody className="divide-border divide-y">
                  {(groupsQuery.data ?? []).map((group) => (
                    <tr key={group.id}>
                      <td className="py-3 pr-4 font-medium">{group.name}</td>
                      <td className="py-3 pr-4">
                        <Badge variant="secondary">{t(`pcClasses.${group.pcClass}`)}</Badge>
                      </td>
                      <td className="py-3 pr-4">{group.pricingProfileName || '—'}</td>
                      <td className="py-3 pr-4">{group.policyName || '—'}</td>
                      <td className="py-3 pr-4">{group.deviceCount}</td>
                      <td className="py-3 text-right">
                        <div className="flex justify-end gap-2">
                          <Button size="sm" variant="outline" onClick={() => startEdit(group)}>
                            <Pencil className="size-3.5" />
                            <span>{t('deviceGroups.edit')}</span>
                          </Button>
                          <Button
                            size="sm"
                            variant="destructive"
                            disabled={group.deviceCount > 0 || deleteMutation.isPending}
                            onClick={() => deleteMutation.mutate(group.id)}
                          >
                            <Trash2 className="size-3.5" />
                            <span>{t('deviceGroups.delete')}</span>
                          </Button>
                        </div>
                      </td>
                    </tr>
                  ))}
                </tbody>
              </table>
            </div>
          )}
        </CardContent>
      </Card>
    </div>
  )
}
