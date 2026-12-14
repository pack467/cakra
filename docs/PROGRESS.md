# Progres Billing Warnet Modern

## [01] Monorepo, solusi .NET, dan CI — SELESAI (14 Desember 2026)

- Dibuat: `Billing.sln` dengan sembilan proyek .NET dan sembilan proyek tes xUnit, konfigurasi build dan versi NuGet terpusat, kerangka Web dengan Tailwind dan shadcn/ui, serta workflow CI Windows dengan artefak TRX dan JUnit XML.
- Keputusan/asumsi: `global.json` memilih SDK .NET 10 yang stabil. CI Web memakai Node.js 24 LTS. Bahasa Indonesia aktif saat halaman dibuka dan dapat diganti ke Bahasa Inggris.
- Cara menguji manual: jalankan `dotnet build` dan `dotnet test` dari root. Di `src/Web`, jalankan `npm ci`, `npm run lint`, `npm test`, dan `npm run build`. Jalankan `npm run dev`, lalu pilih Bahasa Inggris untuk beralih dari “Halo” ke “Hello”.
- Utang teknis / TODO: eksekusi workflow di GitHub menunggu repo terhubung. Tahap berikutnya adalah kontrak bersama (`Shared`).

Build .NET Debug dan Release lulus tanpa warning. Sembilan tes .NET dan dua tes Web lulus. Sintaks workflow lulus `actionlint 1.7.12`.

## [02] Kontrak bersama (`Shared`) — SELESAI (14 Desember 2026)

- Dibuat: tipe `Money` untuk rupiah bertanda dengan operasi `checked`, lima enum, DTO pesan klien dan server, antarmuka hub bertipe kuat, serta konstanta protokol versi 1. `Shared` hanya memakai pustaka bawaan .NET.
- Keputusan/asumsi: ID perangkat, sesi, dan perintah memakai `Guid`. Cap waktu memakai `DateTimeOffset`, nilai saldo di JSON memakai `long`, dan `$type` membedakan perintah server. `Hello` membawa versi protokol untuk validasi saat hub diimplementasikan. Sampel telemetri dapat memuat nilai kosong saat perangkat tidak menyediakan metrik tertentu.
- Cara menguji manual: dari root, jalankan `dotnet test tests/Shared.Tests` untuk memeriksa format rupiah, overflow, struktur pesan, dan serialisasi JSON. Jalankan `dotnet build` serta `dotnet test` untuk memeriksa seluruh solusi.
- Utang teknis / TODO: implementasi hub dan pengiriman perintah dijadwalkan pada Tahap 08. Pekerjaan berikutnya adalah mesin tarif pada Tahap 03.

Build .NET lulus tanpa warning. Seluruh 29 tes .NET lulus, termasuk 20 tes baru untuk uang dan protokol. Build Web dan kedua tes Web juga lulus.

## [03] Mesin tarif — SELESAI (14 Desember 2026)

- Dibuat: `IPricingEngine`, aturan tarif per kelas dan pita waktu, paket, diskon, kupon, tarif minimum, rincian tagihan, serta perhitungan sisa waktu dari saldo. [Panduan aturan tarif](pricing-rules.md) memuat contoh untuk pemilik warnet.
- Keputusan/asumsi: sesuai persetujuan, `Server.Pricing` mereferensikan `Shared` untuk satu tipe `Money`. Mesin menggunakan waktu yang diberikan pemanggil dan aritmetika integer. Waktu hasil pembulatan memakai tarif pada pita yang dilaluinya. Setelah diskon persentase, jumlah yang dibayar dibulatkan ke bawah. Kupon dinilai saat sesi dimulai.
- Cara menguji manual: jalankan `dotnet test tests/Server.Pricing.Tests --collect "XPlat Code Coverage"` dari root. Buka XML Coverlet dan periksa cakupan paket `Server.Pricing`.
- Utang teknis / TODO: integrasi dengan penyimpanan dan alur billing sesi dilakukan pada tahap berikutnya. Berikutnya Tahap 04, lapisan data EF Core.

Build .NET lulus tanpa warning dan seluruh 151 tes .NET lulus. Suite tarif memuat 89 kasus golden berbasis tabel dan empat properti FsCheck dengan 125 sampel per properti. Coverlet mencatat cakupan baris `Server.Pricing` sebesar 96,97%. Build Web dan kedua tes Web juga lulus.

## [04] Lapisan data EF Core — SELESAI (14 Desember 2026)

- Dibuat: 21 entitas domain POCO tanpa atribut EF di `Server.Core` (dikelompokkan per modul), `BillingDbContext` dengan `SqliteBillingDbContext` dan `PostgresBillingDbContext`, 21 konfigurasi Fluent API snake_case (`IEntityTypeConfiguration`), konverter `Money` ke integer/bigint dan `DateTimeOffset` UTC, interceptor PRAGMA SQLite (`journal_mode=WAL`, `foreign_keys=ON`, `busy_timeout=5000`), proteksi append-only pada `ledger_entries` dan `audit_log`, concurrency token `version` pada `sessions`, `products`, dan `shifts`, seeder idempoten `BillingDataSeeder`, helper registrasi `AddBillingData` berbasis `Database:Provider`, serta migrasi awal `InitialCreate` untuk SQLite (`Migrations/Sqlite`) dan PostgreSQL (`Migrations/Postgres`).
- Keputusan/asumsi: sesuai persetujuan, migrasi dipisah lewat folder dan subclass `DbContext` di dalam `Server.Data` tanpa menambah proyek/referensi baru; semua entitas memakai `Guid` (UUIDv7) kecuali `pricing_rules.id` (`long`, selaras dengan `Server.Pricing.PricingRule.Id`) dan `settings.key` (`string`); `sessions.plan_id` bertipe `long?` merujuk ke `pricing_rules.id`; `device_groups` memiliki kolom `pc_class` (`PcClass`, default `Regular`). Saldo dompet dihitung langsung di SQL (`SUM(amount)`) lewat `GetWalletBalanceAsync` tanpa kolom saldo mutable.
- Cara menguji manual: jalankan `dotnet build Billing.sln --configuration Debug`, `dotnet build Billing.sln --configuration Release`, dan `dotnet test Billing.sln --configuration Release --no-build` dari root (pastikan Docker Desktop aktif untuk menjalankan tes Testcontainers PostgreSQL; bila tidak aktif, tes PostgreSQL dilewati otomatis). Cek migrasi dengan `dotnet ef migrations has-pending-model-changes` untuk `SqliteBillingDbContext` dan `PostgresBillingDbContext`.
- Utang teknis / TODO: integrasi registrasi `AddBillingData`, migrasi otomatis saat startup, dan backup sebelum migrasi dilakukan di Tahap 05 (`Server.Api`).

Build .NET Debug dan Release lulus tanpa warning. Seluruh 167 tes .NET lulus (termasuk 13 tes `Server.Data.Tests` pada SQLite file nyata dan PostgreSQL 17 via Testcontainers, serta 5 tes `Server.Core.Tests`), 0 gagal dan 0 dilewati. Pemeriksaan `has-pending-model-changes` untuk kedua provider bersih. Lint, build, dan kedua tes Web juga lulus.

## [Perbaikan Review Tahap 01–04] — SELESAI (14 Desember 2026)

- Dibuat:
  - `MoneyJsonConverter` di `Shared` (dipasang lewat `[JsonConverter]` pada `Money`) agar serialisasi/deserialisasi JSON selalu memakai bilangan bulat rupiah dan menolak objek, string, desimal, `null`, boolean, array, atau overflow dengan `JsonException`.
  - Pemisahan tes kontainer PostgreSQL (`[Trait("Category", "Postgres")]`) ke job CI `ubuntu-latest` tersendiri, filter `Category!=Postgres` pada job `windows-latest`, serta pengaman `docker info --format "{{.OSType}}"` bernilai `linux` pada `DockerFactAttribute`.
  - Perbaikan `PricingEngine` agar `MinimumCharge` hanya berlaku pada durasi pemakaian di luar cakupan paket (`outsideTicks > 0`), sehingga sesi yang seluruhnya tertutup paket prabayar berbiaya Rp 0.
  - Deteksi awal tarif efektif Rp 0 (termasuk diskon 100%) pada `RemainingFor`, batas jangkauan pencarian 30 hari (`PricingEngine.MaxSearchHorizon`), serta cache immutable jadwal mingguan (`RateSchedule`) yang otomatis berganti saat aturan atau kelas PC berubah.
  - Resolusi malas zona waktu WIB (`Asia/Jakarta` -> `SE Asia Standard Time` -> fallback zona tetap `UTC+07:00`) di `PricingContext.ResolveDefaultTimeZone`.
  - Validasi `DelaySeconds` untuk perintah `Shutdown` dan `Restart` di sisi klien (`Client.Service.Commands.PowerCommandValidator`) dan server (`Server.Core.Devices.PowerCommandPolicy` / `DeviceCommand.FromServerCommand`) dengan rentang `0..3600` detik (maksimum 1 jam).
- Keputusan/asumsi: batas atas `DelaySeconds` ditetapkan `3600` detik (1 jam) untuk mencegah timer mati/restart tertunda berhari-hari akibat salah input sekaligus cukup untuk jeda peringatan operator; kontrak `ServerCommands` di `Shared` tidak diubah.
- Catatan wajib tahap mendatang (Utang teknis / TODO):
  - **Tahap 11 (Sesi & billing):** wajib menangani kelas PC yang belum memiliki aturan tarif pada profil (mis. `Console`, sementara seeder hanya mengisi `Regular` dan `VIP`) agar `StartSession`/`MoveSession` menolak lebih awal dengan pesan jelas dan `EndSession` tetap dapat menutup sesi secara aman tanpa macet akibat `InvalidOperationException`.
  - **Tahap 23 (Auto-update):** kontrak `UpdateAvailable` di `Shared` belum memuat hash SHA-256 maupun tanda tangan paket; tambahkan pada protokol v2 (`ProtocolVersion = 2`) di Tahap 23.
  - Berikutnya adalah Tahap 05 (`Server.Api`).

Build .NET Debug dan Release lulus tanpa warning. Seluruh 219 tes .NET lulus (0 gagal, 0 dilewati). Coverlet mencatat cakupan baris `Server.Pricing` sebesar 97,06% (naik dari 96,97%). Lint, build, dan kedua tes Web juga lulus.

## [05] Kerangka host `Server.Api` — RENCANA (14 Desember 2026)

- **Lingkup (sesuai Prompt 05 di `Prompt AI Coder - Billing Warnet.md`):** kerangka host ASP.NET Core modular monolith. Endpoint autentikasi/peran (Tahap 06), pairing perangkat (Tahap 07), SignalR hub & command dispatcher (Tahap 08), serta sesi/billing (Tahap 11) tidak diimplementasikan di tahap ini.
- **Daftar endpoint / hub Tahap 05:**
  - `GET /health` — status kesehatan server (cek koneksi DB + uptime berbasis `TimeProvider`), publik (belum ada auth di Tahap 05).
  - `GET /api/system/info` — info versi server, nama warnet, waktu server UTC (`TimeProvider`), provider DB, uptime, dan ringkasan `ServerOptions`, publik.
  - `GET /openapi/v1.json` & `GET /swagger` — spesifikasi OpenAPI dan Swagger UI, aktif **hanya di lingkungan Development**.
  - `GET /` & fallback non-`/api` — berkas statis hasil build `src/Web` (`wwwroot`) dengan fallback `index.html` (rute `/api/*` yang tidak ditemukan tetap mengembalikan `404 ProblemDetails`).
  - SignalR Hub: belum dipetakan pada Tahap 05 (dijadwalkan pada Tahap 08).
- **Struktur proyek `src/Server.Api`:**
  - `Configuration/` — `ServerOptions`, `OfflinePolicy`, `ServerOptionsValidator`, `appsettings.json`, `appsettings.Development.json`.
  - `Infrastructure/` — `DatabaseStartupInitializer` (backup online SQLite pra-migrasi + `MigrateAsync` + `BillingDataSeeder`), `ApiExceptionHandler` (`ProblemDetails` termasuk pemetaan input `Money` invalid -> 400, `DelaySeconds` invalid -> 400, kelas PC tanpa tarif -> 422, konflik append-only/concurrency -> 409), `ValidationFilter<T>` (FluentValidation), `ServerUptime`, `DatabaseHealthCheck`.
  - `Endpoints/` — `SystemEndpoints` (`/health`, `/api/system/info`).
  - `Modules/` — kerangka 13 modul blueprint §5.1 (`Auth`, `Devices`, `Sessions`, `Pricing`, `Members`, `Pos`, `Shifts`, `Reports`, `Policies`, `Updates`, `Notifications`, `Audit`, `Licensing`) lengkap dengan `Add*Module()`, `Map*Endpoints()`, dan `README.md` per modul, plus `ModuleRegistrationExtensions`.
  - `Program.cs` — `UseWindowsService()`, Kestrel HTTPS (`5443`) + HTTP (`5080`) redirect, Serilog (rolling file `%ProgramData%\Billing\logs`, retensi 14 hari), `TimeProvider.System`, `AddBillingData`, `AddBillingModules`, OpenAPI/Swagger Development, static files + SPA fallback.
- **Urutan kerja (1 sub-tugas = 1 commit TDD):**
  1. Paket NuGet terverifikasi + `ServerOptions` & validasinya.
  2. `DatabaseStartupInitializer` (backup SQLite pra-migrasi + migrasi otomatis + seeder idempoten).
  3. Kerangka 13 modul modular monolith + registrasi `IPricingEngine`.
  4. `ApiExceptionHandler` (`ProblemDetails`) + `ValidationFilter<T>` (FluentValidation).
  5. Wiring `Program.cs`, `/health`, `/api/system/info`, OpenAPI/Swagger Development, static SPA + tes integrasi SQLite & PostgreSQL (`Category=Postgres`).
  6. Uji jalan lokal (`https://localhost:5443`), cakupan Coverlet, pembaruan `README.md` & `PROGRESS.md`, push & cek CI.
