import { useEffect } from 'react'
import { useTranslation } from 'react-i18next'

export default function App() {
  const { t, i18n } = useTranslation()
  const language = i18n.resolvedLanguage ?? 'id'

  useEffect(() => {
    document.documentElement.lang = language
  }, [language])

  return (
    <main className="bg-background text-foreground grid min-h-dvh place-content-center justify-items-center gap-6 px-6 py-12">
      <h1 className="text-5xl font-semibold tracking-tight">{t('greeting')}</h1>
      <select
        aria-label={t('languageLabel')}
        className="bg-background border-input focus-visible:outline-ring rounded-md border px-3 py-2 text-sm focus-visible:outline-2 focus-visible:outline-offset-2"
        value={language}
        onChange={(event) =>
          void i18n.changeLanguage(event.currentTarget.value)
        }
      >
        <option value="id">{t('languages.id')}</option>
        <option value="en">{t('languages.en')}</option>
      </select>
    </main>
  )
}
