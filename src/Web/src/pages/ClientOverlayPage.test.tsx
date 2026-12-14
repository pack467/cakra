import '@testing-library/jest-dom/vitest'
import { act, cleanup, fireEvent, render, screen } from '@testing-library/react'
import { MemoryRouter } from 'react-router'
import { afterEach, beforeEach, describe, expect, it, vi } from 'vitest'
import { AppRoutes } from '@/AppRoutes'
import i18n from '@/i18n'

type MessageListener = (event: MessageEvent) => void

function installMockWebView() {
  const listeners = new Set<MessageListener>()
  const postMessage = vi.fn()

  window.chrome = {
    webview: {
      postMessage,
      addEventListener: (_type, listener) => listeners.add(listener),
      removeEventListener: (_type, listener) => listeners.delete(listener),
    },
  }

  return {
    postMessage,
    emitFromHost(payload: unknown) {
      act(() => {
        const event = { data: payload } as MessageEvent
        for (const listener of listeners) {
          listener(event)
        }
      })
    },
  }
}

describe('ClientOverlayPage (/client/overlay)', () => {
  const fetchSpy = vi.fn()

  beforeEach(async () => {
    fetchSpy.mockReset()
    vi.stubGlobal('fetch', fetchSpy)
    await i18n.changeLanguage('id')
  })

  afterEach(() => {
    cleanup()
    delete window.chrome
    vi.unstubAllGlobals()
  })

  it('displays timer and Rupiah balance, handles collapse/expand, 10m and 1m warnings, and logout confirmation without calling /api', () => {
    const mockHost = installMockWebView()

    render(
      <MemoryRouter initialEntries={['/client/overlay']}>
        <AppRoutes />
      </MemoryRouter>,
    )

    expect(fetchSpy).not.toHaveBeenCalled()

    // Host sends active session timer and balance (integer rupiah).
    mockHost.emitFromHost({
      type: 'TimerUpdated',
      payload: {
        remainingSeconds: 3665,
        balanceRupiah: 15000,
        memberName: 'Budi',
      },
    })

    expect(screen.getByText('Budi')).toBeInTheDocument()
    expect(screen.getByTestId('overlay-timer')).toHaveTextContent('01:01:05')
    expect(screen.getByTestId('overlay-balance')).toHaveTextContent('Rp 15.000')

    // Minimize overlay -> notifies WPF host via SetOverlayCollapsed(true).
    fireEvent.click(screen.getByRole('button', { name: 'Perkecil' }))
    expect(mockHost.postMessage).toHaveBeenCalledWith({
      type: 'SetOverlayCollapsed',
      payload: { collapsed: true },
    })
    expect(screen.getByRole('button', { name: 'Perluas' })).toBeInTheDocument()

    // 10-minute warning arrives while collapsed -> auto-expands and displays amber alert!
    mockHost.emitFromHost({
      type: 'AlertWarning',
      payload: { threshold: 'ten_minutes', remainingSeconds: 600 },
    })
    expect(screen.getByRole('alert')).toHaveTextContent('sisa waktu kurang dari 10 menit')

    // 1-minute warning replaces alert with urgent 1-minute warning.
    mockHost.emitFromHost({
      type: 'AlertWarning',
      payload: { threshold: 'one_minute', remainingSeconds: 60 },
    })
    expect(screen.getByRole('alert')).toHaveTextContent('sisa waktu kurang dari 1 menit')

    // Logout flow requires confirmation before sending RequestLogout.
    fireEvent.click(screen.getByRole('button', { name: 'Logout' }))
    expect(screen.getByText('Akhiri sesi dan kunci PC ini sekarang?')).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'Ya, Akhiri Sesi' }))

    expect(mockHost.postMessage).toHaveBeenCalledWith({
      type: 'RequestLogout',
      payload: {},
    })
    expect(fetchSpy).not.toHaveBeenCalled()
  })
})
