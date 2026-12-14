# Cakra — Software Billing Warnet Modern

Sistem manajemen warnet dan game center modern berbasis server lokal (LAN), klien Windows (Windows Service + WPF/WebView2), dan dashboard web (React + TypeScript + Tailwind + shadcn/ui).

Rancangan teknis lengkap, aturan tarif, keputusan arsitektur, dan progres pengembangan tersedia di:
- [Blueprint Teknis](docs/blueprint.md)
- [Progres Pengembangan](docs/PROGRESS.md)
- [Aturan Mesin Tarif](docs/pricing-rules.md)
- [ADR 0001 — Pilihan Stack](docs/adr/0001-stack.md)
- [ADR 0002 — Pemilihan Algoritma Hash Password](docs/adr/0002-password-hashing.md)

## Prinsip Inti

1. **Server adalah sumber kebenaran** untuk waktu, saldo, dan tarif. Klien hanya menampilkan dan menjalankan perintah.
2. **Keuangan berbasis ledger append-only:** tidak ada kolom saldo yang diubah langsung; saldo dihitung dari `SUM(ledger_entries.amount)` dalam rupiah bulat (`Money` / `long`, tanpa floating point).
3. **Tahan listrik mati dan jaringan putus:** waktu selalu UTC lewat `TimeProvider`, perintah membawa `CommandId` idempoten.
4. **Audit & privasi transparan:** semua aksi sensitif dicatat di `audit_log` append-only.

## Struktur Repositori

```text
src/
  Shared/          # Kontrak protokol SignalR, Money (+ JsonConverter), enum
  Server.Pricing/  # Mesin tarif murni (tarif pita waktu, paket, diskon, kupon, sisa waktu)
  Server.Core/     # Entitas domain POCO per modul & kebijakan perintah
  Server.Data/     # EF Core BillingDbContext, SQLite (WAL) & PostgreSQL, migrasi, seeder
  Server.Api/      # Host ASP.NET Core (Windows Service + REST + SignalR + Web)
  Client.Service/  # Windows Service klien (SYSTEM)
  Client.Shell/    # Lock screen & overlay klien (WPF + WebView2)
  Client.Updater/  # Pengunduh & penerap update klien
  Web/             # Dashboard operator/owner & UI layar kunci (React + Vite + i18n id/en)
tests/             # Proyek tes xUnit per modul + integrasi SQLite & PostgreSQL (Testcontainers)
tools/             # ClientSimulator & utilitas pendukung
installer/         # Installer MSI (WiX)
docs/              # Blueprint, ADR, progres, dan panduan
```

## Prasyarat

- **Windows 10 / 11 x64** (untuk membangun dan menguji proyek WPF `Client.Shell`).
- **.NET 10 SDK x64** (`dotnet --list-sdks`).
- **Node.js 24 LTS (>= 24.15) atau 26 LTS** dan `npm` untuk `src/Web`.
- **Docker (Linux containers)** opsional untuk menjalankan tes integrasi PostgreSQL via Testcontainers (dilewati otomatis bila tidak tersedia).

## Build & Pengujian

### Solusi .NET

Dari root repositori:

```powershell
dotnet build Billing.sln --configuration Release
dotnet test Billing.sln --configuration Release --no-build
```

Untuk memisahkan tes PostgreSQL (sama seperti alur CI):

```powershell
# Tanpa kontainer PostgreSQL (jalan di Windows)
dotnet test Billing.sln --configuration Release --filter "Category!=Postgres"

# Khusus tes integrasi PostgreSQL (butuh Docker Linux containers)
dotnet test tests/Server.Data.Tests/Server.Data.Tests.csproj --configuration Release --filter "Category=Postgres"
dotnet test tests/Server.Api.Tests/Server.Api.Tests.csproj --configuration Release --filter "Category=Postgres"
```

### Menjalankan Server Lokal (`Server.Api`)

Bangun antarmuka web terlebih dahulu (agar berkas statis tersalin otomatis ke `wwwroot` output server), lalu jalankan server:

```powershell
Set-Location src/Web
npm ci
npm run build
Set-Location ../..
dotnet run --project src/Server.Api
```

- Web UI & SPA: `https://localhost:5443` (HTTP `http://localhost:5080` otomatis redirect ke HTTPS `5443`). Saat server kosong pertama kali dijalankan, browser otomatis diarahkan ke `/setup` untuk membuat akun Owner pertama lalu `/setup-2fa`.
- Health check (publik): `GET https://localhost:5443/health`
- Info publik login/setup: `GET https://localhost:5443/api/system/public-info`
- Info sistem lengkap (`CanManage` — Admin/Owner): `GET https://localhost:5443/api/system/info`
- SignalR Hubs: `wss://localhost:5443/hubs/client` (`Authorization: Device <deviceId>:<deviceSecret>`) dan `wss://localhost:5443/hubs/dashboard` (cookie dashboard `CanOperate`)
- OpenAPI & Swagger UI (**Development saja**): `https://localhost:5443/openapi/v1.json` dan `https://localhost:5443/swagger`
- Log bergulir Serilog (retensi 14 hari): default `%ProgramData%\Billing\logs` (bisa diubah lewat `Server:LogDirectory`).
- Key ring DataProtection (DPAPI di Windows): default `%ProgramData%\Billing\keys` (bisa diubah lewat `Server:KeysDirectory`).

### Antarmuka Web

```powershell
Set-Location src/Web
npm ci
npm run lint
npm test
npm run build
```

Untuk mode pengembangan lokal:

```powershell
npm run dev
```

## CI (GitHub Actions)

Workflow [.github/workflows/ci.yml](.github/workflows/ci.yml) menjalankan tiga job:
- **`.NET` (`windows-latest`):** build Release seluruh solusi dan tes non-PostgreSQL (`Category!=Postgres`) dengan laporan TRX.
- **`PostgreSQL` (`ubuntu-latest`):** build dan tes integrasi PostgreSQL (`Category=Postgres`) dengan Testcontainers Linux.
- **`Web` (`windows-latest`):** `npm ci`, ESLint, Vitest (laporan JUnit XML), dan build produksi Vite.

## Status Saat Ini

- **Fase 0 (Fondasi) — Tahap 01–05 selesai:** monorepo & CI, kontrak `Shared`, mesin tarif `Server.Pricing`, lapisan data EF Core SQLite/PostgreSQL, dan kerangka host `Server.Api`.
- **Fase 1 (MVP) — Tahap 06 (`Auth & Roles`) selesai:** login cookie `HttpOnly` + `Secure` + `SameSite=Strict`, proteksi Antiforgery (`X-XSRF-TOKEN`), hash password PBKDF2 ([ADR 0002](docs/adr/0002-password-hashing.md)), lockout 5x gagal/15 menit berbasis `TimeProvider`, rate limiter per IP, 2FA TOTP RFC 6238 wajib untuk Owner (secret terenkripsi `IDataProtector`/DPAPI), setup Owner pertama aman konkuren, CRUD `/api/users` dengan policy `CanOperate`/`CanManage`/`OwnerOnly`, audit append-only, serta UI dashboard Web (`/setup`, `/login`, `/setup-2fa`, `/`, `/users`, `/forbidden`) dengan i18n `id`/`en`.
- **Fase 1 (MVP) — Tahap 07 (`Devices & Pairing`) selesai:** token pairing berkuota/kedaluwarsa (hash SHA-256), `POST /api/devices/pair` (bebas CSRF, rate-limited per IP, klaim kuota atomik, deteksi kloning image, re-pair rotasi secret), skema autentikasi `"Device"` (`Authorization: Device <deviceId>:<deviceSecret>` constant-time) + `GET /api/devices/me`, CRUD `/api/device-groups` & `/api/devices`, `POST /api/devices/{id}/revoke`, lookup lintas modul `Pricing`/`Policies`, serta halaman Web `/devices` (kode pairing besar + perintah `ClientSetup.msi` siap salin) dan `/device-groups`.
- **Fase 1 (MVP) — Tahap 08 (`SignalR Hub, Heartbeat, & CommandDispatcher`) selesai:** `ClientHub` (`/hubs/client`, skema `"Device"`, validasi `ProtocolVersion` & `DeviceId`, grace disconnect 15 detik, `Heartbeat` + `ISessionHeartbeatService`, `TamperEvent` + audit + alert, `CommandAck`), `DashboardHub` (`/hubs/dashboard`, cookie `CanOperate`, grup `"operators"`, push `DeviceStatusChanged`/`SessionChanged`/`AlertRaised`), `ConnectionRegistry` & `SignalRDeviceSessionTerminator` (revoke langsung memutus koneksi aktif), `CommandDispatcher` idempoten (timeout ack 10 detik, retry maks 3x memakai `CommandId` sama, antrean offline & kedaluwarsa `Message` 5 menit), endpoint REST `POST /api/devices/{id}/commands/{lock|unlock|message|restart|shutdown}` & `GET /api/devices/{id}/commands`, serta `DeviceWatchdog` (`BackgroundService` tiap 10 detik menandai `Offline` bila > 20 detik).
- **Fase 1 (MVP) — Tahap 09 (`Client.Service`) selesai:** Windows Worker Service (`UseWindowsService`) klien di `src/Client.Service` dengan konfigurasi `%ProgramData%\Billing\client.json`, secret terenkripsi DPAPI `LocalMachine` (`device.secret`) + ACL ketat, pairing pertama (`POST /api/devices/pair`, `machineFingerprint` SHA-256 dari `MachineGuid` + MAC fisik utama), koneksi SignalR dengan backoff `0,2,5,10,30,30...` dan pinning sertifikat SHA-256 (fail-closed), `MonotonicServerClock` kebal ubah jam Windows, `SessionStateMachine` eksplisit (cakupan 100% line & branch), kebijakan offline (`GraceThenLock`/`LockImmediately`/`ContinueAndReconcile`), `PersistentEventQueue` JSON Lines tahan crash, `CommandExecutor` idempoten (cache persisten 200 perintah, jeda minimal 10 detik + mode `PowerDryRun`), Named Pipe IPC `Billing.Shell` ber-`PipeSecurity`, serta `ShellWatchdog` + adapter Win32 (`CsWin32`).
- **Fase 1 (MVP) — Tahap 10 (`Client.Shell`) selesai:** Aplikasi WPF + WebView2 (`Microsoft.Web.WebView2`) single-instance di `src/Client.Shell` yang terhubung 100% ke `Client.Service` lewat Named Pipe `Billing.Shell` (tanpa akses langsung ke `Server.Api`, *fail-closed* ke layar kunci saat pipe putus). Menyajikan bundel lokal `src/Web/dist` secara offline lewat `SetVirtualHostNameToFolderMapping` (`https://shell.cakra.local`), menampilkan layar kunci `/client/lock` (Login Member + keypad angka, Mode Tamu, Panggil Operator, pesan operator) dengan `CurtainWindow` multi-monitor dan blokir `Alt+F4`, serta overlay `/client/overlay` (timer halus, saldo Rupiah bulat, peringatan 10 menit & 1 menit, perkecil/perluas, Launcher placeholder, Logout). Mendukung mode pengaman dev (`--dev --windowed`, pintasan keluar darurat `Ctrl+Shift+Alt+Q` hanya aktif saat `--dev`).
- **Fase 1 (MVP) — Tahap 11 (`Sessions` & Billing Server) selesai:** Mesin sesi penuh untuk `PrepaidGuest`, `PostpaidGuest`, dan `Member` dengan tabel `session_segments` + partial unique index anti-sesi-ganda pada SQLite & PostgreSQL, integrasi `IPricingEngine` (`PricingContextLoader` + penolakan `422` kelas PC tanpa tarif saat start/move & penutupan aman ber-audit saat end), `SessionService` & REST `/api/sessions` (`start`/`extend`/`move`/`pause`/`resume`/`end`), `SessionTicker` (peringatan 10m/1m, auto-`Expired`, timeout pemulihan listrik mati > 3 menit pada `last_seen_at`), pemulihan startup `Recovering` (jeda ≤ 3 menit tidak ditagih), `IWalletService` MVP append-only + `/api/members` & top-up, aktivasi `ClientHub.LoginRequest` (rate limit 5x/menit/PC) & `LogoutRequest`, serta feedback penolakan login ke `Client.Shell`.
- **Fase 1 (MVP) — Tahap 12 (`Dashboard Operator — Grid PC Realtime`) selesai:** Halaman utama `/` di `src/Web` terhubung realtime ke `/hubs/dashboard` (`@microsoft/signalr` + `TanStack Query` + `Zustand`), menampilkan 6 status PC aksesibel (warna + ikon + label teks), filter Grup PC & status, tampilan Kartu/Tabel, Mode Layar Sentuh, tema Gelap/Terang, pusat notifikasi lonceng (`Tamper` & `OperatorCalled` dari `ClientHub.ChatMessage`), panel samping `PcActionSheet` (mulai sesi `PrepaidGuest`/`PostpaidGuest`/`Member`, tambah waktu, pindah PC, jeda/lanjut, akhiri sesi, kirim pesan & perintah daya dengan `commandId` UUID + dialog konfirmasi destruktif), pintasan keyboard (`Ctrl+K`, angka PC + `Enter`, `T`, `M`, `L`, `?`), serta code-splitting Vite (`index.js` 429,63 kB tanpa chunk warning).
- **Berikutnya:** Tahap 13 — POS & Kasir (katalog produk, keranjang kasir, pelunasan tagihan `PostpaidGuest`, dan struk).
