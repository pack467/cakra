import { useState } from 'react'
import { QueryClient, QueryClientProvider } from '@tanstack/react-query'
import { BrowserRouter } from 'react-router'
import { AppRoutes } from './AppRoutes'

// Support WebView2 offline local virtual host navigation (index.html?shellRoute=/client/lock).
function syncInitialShellRoute(): void {
  const params = new URLSearchParams(window.location.search)
  const shellRoute = params.get('shellRoute')
  if (shellRoute && shellRoute.startsWith('/client/')) {
    window.history.replaceState(null, '', shellRoute)
  }
}

syncInitialShellRoute()

export default function App() {
  const [queryClient] = useState(
    () =>
      new QueryClient({
        defaultOptions: {
          queries: {
            retry: false,
            refetchOnWindowFocus: false,
          },
        },
      }),
  )

  return (
    <QueryClientProvider client={queryClient}>
      <BrowserRouter>
        <AppRoutes />
      </BrowserRouter>
    </QueryClientProvider>
  )
}
