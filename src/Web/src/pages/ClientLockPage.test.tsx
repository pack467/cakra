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

describe('ClientLockPage (/client/lock)', () => {
  const fetchSpy = vi.fn()

  beforeEach(async () => {
    fetchSpy.mockReset()
    vi.stubGlobal('fetch', fetchSpy)
    window.localStorage.clear()
    await i18n.changeLanguage('id')
  })

  afterEach(() => {
    cleanup()
    delete window.chrome
    vi.unstubAllGlobals()
  })

  it('renders completely offline without calling /api, handles keypad PIN login, guest mode, language switch, call operator, and operator messages', () => {
    const mockHost = installMockWebView()

    render(
      <MemoryRouter initialEntries={['/client/lock']}>
        <AppRoutes />
      </MemoryRouter>,
    )

    // Zero network requests to Server.Api!
    expect(fetchSpy).not.toHaveBeenCalled()
    expect(mockHost.postMessage).toHaveBeenCalledWith({ type: 'WebReady', payload: {} })

    // Host pushes theme + devMode + connected state.
    mockHost.emitFromHost({
      type: 'HostSnapshot',
      payload: {
        state: 'Locked',
        pipeConnected: true,
        remainingSeconds: null,
        balanceRupiah: null,
        memberName: null,
        theme: { cafeName: 'Garuda Esports', logoUrl: null, accentColor: '#2563eb' },
        devMode: true,
      },
    })

    expect(screen.getByText('Garuda Esports')).toBeInTheDocument()
    expect(screen.getByText('Terhubung')).toBeInTheDocument()
    expect(screen.getByText(/DEV MODE/)).toBeInTheDocument()

    // Empty submit shows validation message.
    fireEvent.click(screen.getByRole('button', { name: 'Masuk' }))
    expect(screen.getByText('Username dan PIN wajib diisi.')).toBeInTheDocument()

    // Fill username and tap touch keypad digits 1-2-3-4.
    fireEvent.change(screen.getByLabelText('Username Member'), { target: { value: 'budi01' } })
    fireEvent.click(screen.getByRole('button', { name: '1' }))
    fireEvent.click(screen.getByRole('button', { name: '2' }))
    fireEvent.click(screen.getByRole('button', { name: '3' }))
    fireEvent.click(screen.getByRole('button', { name: '4' }))
    fireEvent.click(screen.getByRole('button', { name: 'Masuk' }))

    expect(mockHost.postMessage).toHaveBeenCalledWith({
      type: 'SubmitLogin',
      payload: { username: 'budi01', pin: '1234' },
    })

    // Switch to Guest Mode tab.
    fireEvent.click(screen.getByRole('button', { name: /Mode Tamu/i }))
    expect(screen.getByText('Hubungi kasir untuk membuka PC ini.')).toBeInTheDocument()

    // Call operator posts CallOperator message.
    fireEvent.click(screen.getByRole('button', { name: /Panggil Operator/i }))
    expect(mockHost.postMessage).toHaveBeenCalledWith({
      type: 'CallOperator',
      payload: { message: null },
    })
    expect(screen.getByRole('status')).toHaveTextContent('Permintaan panggilan operator telah dikirim.')

    // Operator sends message -> displayed and dismissible.
    mockHost.emitFromHost({
      type: 'OperatorMessage',
      payload: { text: 'Silakan pindah ke PC-05', serverTimeUtc: null },
    })
    expect(screen.getByText('Silakan pindah ke PC-05')).toBeInTheDocument()
    fireEvent.click(screen.getByRole('button', { name: 'Tutup' }))
    expect(screen.queryByText('Silakan pindah ke PC-05')).not.toBeInTheDocument()

    // Switch language to English.
    fireEvent.click(screen.getByRole('button', { name: 'EN' }))
    expect(screen.getByText('Contact the cashier to unlock this PC.')).toBeInTheDocument()
    expect(mockHost.postMessage).toHaveBeenCalledWith({
      type: 'ChangeLanguage',
      payload: { language: 'en' },
    })

    expect(fetchSpy).not.toHaveBeenCalled()
  })
})
