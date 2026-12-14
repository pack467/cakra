import { ShieldAlert } from 'lucide-react'
import { useTranslation } from 'react-i18next'
import { Link } from 'react-router'
import { Button } from '@/components/ui/button'
import { Card, CardContent, CardDescription, CardHeader, CardTitle } from '@/components/ui/card'

export function ForbiddenPage() {
  const { t } = useTranslation()

  return (
    <div className="bg-muted/30 grid min-h-dvh place-items-center p-4">
      <Card className="w-full max-w-md text-center">
        <CardHeader className="items-center">
          <div className="bg-destructive/10 text-destructive mb-2 flex size-12 items-center justify-center rounded-full">
            <ShieldAlert className="size-6" />
          </div>
          <h1 className="text-3xl font-bold tracking-tight">{t('forbidden.code')}</h1>
          <CardTitle>{t('forbidden.title')}</CardTitle>
          <CardDescription>{t('forbidden.description')}</CardDescription>
        </CardHeader>
        <CardContent>
          <Button asChild>
            <Link to="/">{t('forbidden.backHome')}</Link>
          </Button>
        </CardContent>
      </Card>
    </div>
  )
}
