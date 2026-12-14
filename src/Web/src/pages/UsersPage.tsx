import { useMemo, useState } from 'react'
import { zodResolver } from '@hookform/resolvers/zod'
import { useMutation, useQuery, useQueryClient } from '@tanstack/react-query'
import { UserPlus, UserX } from 'lucide-react'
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
import { api, type AuthUser, type UserRole } from '@/lib/api'
import { useAuth } from '@/lib/auth-context'
import { formatApiError } from '@/lib/error-messages'

const USERNAME_REGEX = /^[a-zA-Z0-9._-]+$/

export function UsersPage() {
  const { t } = useTranslation()
  const { user: currentUser } = useAuth()
  const queryClient = useQueryClient()

  const [feedback, setFeedback] = useState<{ kind: 'error' | 'success'; message: string } | null>(
    null,
  )

  const usersQuery = useQuery({
    queryKey: ['users'],
    queryFn: () => api.listUsers(),
  })

  const availableRoles: UserRole[] =
    currentUser?.role === 'Owner' ? ['Operator', 'Admin', 'Owner'] : ['Operator', 'Admin']

  const schema = useMemo(
    () =>
      z.object({
        username: z
          .string()
          .trim()
          .min(1, t('validation.usernameRequired'))
          .min(3, t('validation.usernameMin'))
          .max(64, t('validation.usernameMax'))
          .regex(USERNAME_REGEX, t('validation.usernamePattern')),
        password: z
          .string()
          .min(1, t('validation.passwordRequired'))
          .min(8, t('validation.passwordMin')),
        role: z.enum(['Operator', 'Admin', 'Owner']),
      }),
    [t],
  )

  type CreateUserValues = z.infer<typeof schema>

  const form = useForm<CreateUserValues>({
    resolver: zodResolver(schema),
    defaultValues: {
      username: '',
      password: '',
      role: 'Operator',
    },
  })

  const createMutation = useMutation({
    mutationFn: (values: CreateUserValues) =>
      api.createUser({
        username: values.username.trim(),
        password: values.password,
        role: values.role,
      }),
    onSuccess: async () => {
      form.reset({ username: '', password: '', role: 'Operator' })
      setFeedback({ kind: 'success', message: t('users.createdSuccess') })
      await queryClient.invalidateQueries({ queryKey: ['users'] })
    },
    onError: (error) => {
      setFeedback({ kind: 'error', message: formatApiError(error, t) })
    },
  })

  const deactivateMutation = useMutation({
    mutationFn: (userId: string) => api.deactivateUser(userId),
    onSuccess: async () => {
      setFeedback({ kind: 'success', message: t('users.deactivatedSuccess') })
      await queryClient.invalidateQueries({ queryKey: ['users'] })
    },
    onError: (error) => {
      setFeedback({ kind: 'error', message: formatApiError(error, t) })
    },
  })

  const activeOwnerCount = (usersQuery.data ?? []).filter(
    (entry) => entry.role === 'Owner' && entry.isActive,
  ).length

  function canDeactivate(target: AuthUser): boolean {
    if (!target.isActive) {
      return false
    }
    if (currentUser?.role !== 'Owner' && target.role === 'Owner') {
      return false
    }
    if (target.role === 'Owner' && activeOwnerCount <= 1) {
      return false
    }
    return true
  }

  return (
    <div className="grid gap-6">
      <div>
        <h1 className="text-2xl font-semibold tracking-tight">{t('users.title')}</h1>
        <p className="text-muted-foreground text-sm">{t('users.subtitle')}</p>
      </div>

      {feedback && (
        <Alert variant={feedback.kind === 'error' ? 'destructive' : 'default'}>
          {feedback.message}
        </Alert>
      )}

      <Card>
        <CardHeader>
          <CardTitle className="flex items-center gap-2 text-base">
            <UserPlus className="size-4" />
            <span>{t('users.addTitle')}</span>
          </CardTitle>
        </CardHeader>
        <CardContent>
          <Form {...form}>
            <form
              onSubmit={form.handleSubmit((values) => {
                setFeedback(null)
                createMutation.mutate(values)
              })}
              className="grid gap-4 md:grid-cols-4 md:items-end"
              noValidate
            >
              <FormField
                control={form.control}
                name="username"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('users.usernameLabel')}</FormLabel>
                    <FormControl>
                      <Input autoComplete="off" {...field} />
                    </FormControl>
                    <FormMessage />
                  </FormItem>
                )}
              />

              <FormField
                control={form.control}
                name="password"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('users.passwordLabel')}</FormLabel>
                    <FormControl>
                      <Input type="password" autoComplete="new-password" {...field} />
                    </FormControl>
                    <FormMessage />
                  </FormItem>
                )}
              />

              <FormField
                control={form.control}
                name="role"
                render={({ field }) => (
                  <FormItem>
                    <FormLabel>{t('users.roleLabel')}</FormLabel>
                    <FormControl>
                      <select
                        className="border-input bg-background focus-visible:outline-ring h-9 w-full rounded-md border px-3 text-sm focus-visible:outline-2 focus-visible:outline-offset-2"
                        value={field.value}
                        onChange={field.onChange}
                        onBlur={field.onBlur}
                        name={field.name}
                      >
                        {availableRoles.map((role) => (
                          <option key={role} value={role}>
                            {t(`roles.${role}`)}
                          </option>
                        ))}
                      </select>
                    </FormControl>
                    <FormMessage />
                  </FormItem>
                )}
              />

              <Button type="submit" disabled={createMutation.isPending}>
                {createMutation.isPending ? t('users.creating') : t('users.createButton')}
              </Button>
            </form>
          </Form>
        </CardContent>
      </Card>

      <Card>
        <CardHeader>
          <CardTitle className="text-base">{t('users.listTitle')}</CardTitle>
          <CardDescription>
            {usersQuery.data ? `${usersQuery.data.length}` : ''}
          </CardDescription>
        </CardHeader>
        <CardContent>
          {usersQuery.isLoading ? (
            <p className="text-muted-foreground text-sm">{t('loading')}</p>
          ) : usersQuery.isError ? (
            <Alert variant="destructive">{formatApiError(usersQuery.error, t)}</Alert>
          ) : (
            <div className="overflow-x-auto">
              <table className="w-full text-left text-sm">
                <thead className="border-border text-muted-foreground border-b text-xs uppercase">
                  <tr>
                    <th className="py-2 pr-4 font-medium">{t('users.colUsername')}</th>
                    <th className="py-2 pr-4 font-medium">{t('users.colRole')}</th>
                    <th className="py-2 pr-4 font-medium">{t('users.colTwoFactor')}</th>
                    <th className="py-2 pr-4 font-medium">{t('users.colStatus')}</th>
                    <th className="py-2 text-right font-medium">{t('users.colActions')}</th>
                  </tr>
                </thead>
                <tbody className="divide-border divide-y">
                  {(usersQuery.data ?? []).map((entry) => (
                    <tr key={entry.id}>
                      <td className="py-3 pr-4 font-medium">{entry.username}</td>
                      <td className="py-3 pr-4">
                        <Badge variant="secondary">{t(`roles.${entry.role}`)}</Badge>
                      </td>
                      <td className="py-3 pr-4">
                        <Badge variant={entry.twoFactorEnabled ? 'default' : 'outline'}>
                          {entry.twoFactorEnabled
                            ? t('home.twoFactorActive')
                            : t('home.twoFactorInactive')}
                        </Badge>
                      </td>
                      <td className="py-3 pr-4">
                        <Badge variant={entry.isActive ? 'default' : 'destructive'}>
                          {entry.isActive ? t('users.statusActive') : t('users.statusInactive')}
                        </Badge>
                      </td>
                      <td className="py-3 text-right">
                        {canDeactivate(entry) && (
                          <Button
                            variant="destructive"
                            size="sm"
                            disabled={deactivateMutation.isPending}
                            onClick={() => {
                              setFeedback(null)
                              deactivateMutation.mutate(entry.id)
                            }}
                          >
                            <UserX className="size-3.5" />
                            <span>
                              {deactivateMutation.isPending
                                ? t('users.deactivating')
                                : t('users.deactivate')}
                            </span>
                          </Button>
                        )}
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
