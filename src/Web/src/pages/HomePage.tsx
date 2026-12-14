import { ShieldCheck, UserCheck } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { Badge } from '@/components/ui/badge'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'
import { useAuth } from '@/lib/auth-context'

export function HomePage() {
  const { t } = useTranslation()
  const { publicInfo, user } = useAuth()

  return (
    <div className="grid gap-6">
      <div>
        <h1 className="text-2xl font-semibold tracking-tight">{t('home.title')}</h1>
        <p className="text-muted-foreground text-sm">
          {t('home.welcome', { username: user?.username ?? '' })} —{' '}
          {t('home.subtitle', {
            cafeName: publicInfo?.cafeName ?? t('appTitle'),
            version: publicInfo?.version ?? '1.0.0',
          })}
        </p>
      </div>

      <div className="grid gap-4 md:grid-cols-2">
        <Card>
          <CardHeader>
            <div className="flex items-center justify-between">
              <CardTitle className="text-base">{t('home.roleCardTitle')}</CardTitle>
              <UserCheck className="text-muted-foreground size-4" />
            </div>
            <CardDescription>{t('home.roleCardDesc')}</CardDescription>
          </CardHeader>
          <CardContent>
            {user && <Badge>{t(`roles.${user.role}`)}</Badge>}
          </CardContent>
        </Card>

        <Card>
          <CardHeader>
            <div className="flex items-center justify-between">
              <CardTitle className="text-base">{t('home.twoFactorCardTitle')}</CardTitle>
              <ShieldCheck className="text-muted-foreground size-4" />
            </div>
          </CardHeader>
          <CardContent className="flex items-center justify-between gap-4">
            <Badge variant={user?.twoFactorEnabled ? 'default' : 'outline'}>
              {user?.twoFactorEnabled ? t('home.twoFactorActive') : t('home.twoFactorInactive')}
            </Badge>
            <Button variant="outline" size="sm" asChild>
              <Link to="/setup-2fa">{t('home.manageTwoFactor')}</Link>
            </Button>
          </CardContent>
        </Card>
      </div>

      <Card>
        <CardHeader>
          <CardTitle className="text-base">{t('home.roadmapTitle')}</CardTitle>
          <CardDescription>{t('home.roadmapBody')}</CardDescription>
        </CardHeader>
      </Card>
    </div>
  )
}
