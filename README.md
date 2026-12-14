# Cakra — Software Billing Warnet Modern

Sistem manajemen warnet dan game center modern berbasis server lokal (LAN), klien Windows (Windows Service + WPF/WebView2), dan dashboard web (React + TypeScript + Tailwind + shadcn/ui).

Rancangan teknis lengkap, aturan tarif, keputusan arsitektur, dan progres pengembangan tersedia di:
- [Blueprint Teknis](docs/blueprint.md)
- [Progres Pengembangan](docs/PROGRESS.md)
- [Aturan Mesin Tarif](docs/pricing-rules.md)
- [ADR 0001 — Pilihan Stack](docs/adr/0001-stack.md)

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

- Web UI & SPA: `https://localhost:5443` (HTTP `http://localhost:5080` otomatis redirect ke HTTPS `5443`).
- Health check: `GET https://localhost:5443/health`
- Info sistem: `GET https://localhost:5443/api/system/info`
- OpenAPI & Swagger UI (**Development saja**): `https://localhost:5443/openapi/v1.json` dan `https://localhost:5443/swagger`
- Log bergulir Serilog (retensi 14 hari): default `%ProgramData%\Billing\logs` (bisa diubah lewat `Server:LogDirectory`).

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

- **Fase 0 (Fondasi) — Tahap 01–05 selesai:** monorepo & CI, kontrak `Shared`, mesin tarif `Server.Pricing` (cakupan baris 97,06%), lapisan data EF Core SQLite/PostgreSQL beserta migrasi awal, dan kerangka host `Server.Api` (Windows Service, Kestrel HTTPS/HTTP redirect, Serilog, 13 modul modular monolith, migrasi otomatis + backup SQLite pra-migrasi, `ProblemDetails`, FluentValidation, `/health`, `/api/system/info`, OpenAPI/Swagger Development, serta penyajian SPA `wwwroot`).
- **Berikutnya:** Tahap 06 — Modul `Auth & Roles` (autentikasi dashboard, peran, lockout, dan 2FA Owner).
