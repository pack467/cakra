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

## [05] Kerangka host `Server.Api` — SELESAI (14 Desember 2026)

- **Lingkup (sesuai Prompt 05 di `Prompt AI Coder - Billing Warnet.md`):** kerangka host ASP.NET Core modular monolith. Endpoint autentikasi/peran (Tahap 06), pairing perangkat (Tahap 07), SignalR hub & command dispatcher (Tahap 08), serta sesi/billing (Tahap 11) tidak diimplementasikan di tahap ini.
- **Dibuat:**
  - `ServerOptions` (`CafeName`, `HttpsPort=5443`, `HttpPort=5080`, `EnableHttpsRedirection`, `OfflinePolicy=GraceThenLock`, `RecoveryWindowMinutes=3`, `OfflineGraceMinutes=10`, `LogDirectory`, `AutoMigrate`, `SeedDefaultData`) + validasi FluentValidation `ServerOptionsValidator`, serta `appsettings.json` / `appsettings.Development.json` bebas rahasia.
  - `DatabaseStartupInitializer`: backup online SQLite pra-migrasi (`SqliteConnection.BackupDatabase`, timestamp UTC via `TimeProvider`) bila berkas SQLite sudah ada dan ada migrasi tertunda, dilanjut `MigrateAsync` dan `BillingDataSeeder.SeedAsync` idempoten. Juga perbaikan `SqlitePragmaConnectionInterceptor` agar melewati `PRAGMA journal_mode = WAL` saat EF Core membuka koneksi pengecekan `ReadOnly`.
  - Kerangka 13 modul modular monolith (`Auth`, `Devices`, `Sessions`, `Pricing`, `Members`, `Pos`, `Shifts`, `Reports`, `Policies`, `Updates`, `Notifications`, `Audit`, `Licensing`) di `src/Server.Api/Modules/`, masing-masing memiliki `Add*Module()`, `Map*Endpoints()`, dan `README.md` satu paragraf, plus `ModuleRegistrationExtensions` dan registrasi singleton `IPricingEngine`.
  - `ApiExceptionHandler` (`ProblemDetails`: `ValidationException`/JSON/invalid `Money`/`ArgumentException` -> `400`, tarif kelas PC belum diatur dari `Server.Pricing` -> `422`, `AppendOnlyViolationException`/`DbUpdateConcurrencyException` -> `409`, error tak terduga -> `500` tanpa bocor stack trace di Production) dan `ValidationFilter<T>` (`WithValidation<T>()`).
  - Host `Program.cs`: `UseWindowsService()`, Kestrel HTTPS (`5443`) + HTTP (`5080`) redirect (`307`), Serilog (Console + rolling file harian `%ProgramData%\Billing\logs`, retensi 14 hari), `TimeProvider.System`, `ServerUptime` (diinisialisasi langsung saat boot), `DatabaseHealthCheck`, `GET /health`, `GET /api/system/info`, OpenAPI (`/openapi/v1.json`) & Swagger UI (`/swagger`) khusus `Development`, serta penyajian berkas statis hasil build `src/Web` (`wwwroot`) dengan fallback `index.html` dan `404 ProblemDetails` untuk rute `/api/*` yang tidak ditemukan.
  - Pembaruan `.github/workflows/ci.yml` agar job `PostgreSQL` (`ubuntu-latest`) menjalankan tes `Category=Postgres` pada `Server.Data.Tests` dan `Server.Api.Tests`.
- **Paket NuGet baru (resmi, stabil >2 minggu):** `Microsoft.Extensions.Hosting.WindowsServices` `10.0.15`, `Microsoft.AspNetCore.OpenApi` `10.0.15`, `Swashbuckle.AspNetCore.SwaggerUI` `10.3.1`, `Serilog.AspNetCore` `10.0.0`, `Serilog.Sinks.File` `7.0.0`, `FluentValidation` `12.2.0`, `FluentValidation.DependencyInjectionExtensions` `12.2.0`, serta untuk tes `Microsoft.AspNetCore.Mvc.Testing` `10.0.15` dan `Microsoft.Extensions.TimeProvider.Testing` `10.11.1`.
- **Keputusan/asumsi:** berkas hasil build `src/Web/dist` disalin lewat target MSBuild ke `$(OutDir)wwwroot` dan `$(PublishDir)wwwroot` bila tersedia agar artefak JS tidak di-commit ke Git dan CI `.NET` tetap lulus tanpa harus menjalankan `npm run build` lebih dulu. `ServerUptime` di-resolve saat startup agar `uptimeSeconds` akurat sejak boot.
- **Cara menguji manual:** bangun web (`npm run build` di `src/Web`), lalu jalankan `dotnet run --project src/Server.Api`. Cek `http://localhost:5080/api/system/info` (redirect 307 ke `https://localhost:5443`), `GET https://localhost:5443/health`, `GET https://localhost:5443/api/system/info`, `https://localhost:5443/`, dan di Development `https://localhost:5443/swagger`.
- **Utang teknis / TODO:**
  - **Tahap 06:** modul `Auth & Roles` (login cookie, peran Operator/Admin/Owner, lockout, 2FA Owner, proteksi endpoint sensitif `401`/`403`).
  - **Tahap 07–08:** pairing perangkat, SignalR Hub, dan `CommandDispatcher` idempoten (memakai `PowerCommandPolicy` / `DeviceCommand.FromServerCommand`).
  - **Tahap 11:** penanganan kelas PC tanpa tarif (mis. `Console`) agar `StartSession`/`MoveSession` menolak lebih awal dan `EndSession` tetap dapat menutup sesi secara aman.
  - **Tahap 23:** penambahan hash/tanda tangan pada `UpdateAvailable` (protokol v2).

Build .NET Debug dan Release lulus tanpa warning. Seluruh 244 tes .NET lulus (0 gagal, 0 dilewati); filter `Category!=Postgres` (242/242) dan `Category=Postgres` (2/2) lulus. Coverlet mencatat cakupan baris `Server.Pricing` 97,06% dan `Server.Api` 70,91%. Lint, build, dan kedua tes Web juga lulus. Uji jalan lokal nyata pada `https://localhost:5443` dan `http://localhost:5080` berhasil.

## [06] Auth & Roles — SELESAI (14 Desember 2026)

- **Dibuat:**
  - **ADR & skema DB:** [ADR 0002](adr/0002-password-hashing.md) (pemilihan `PasswordHasher<User>` PBKDF2 bawaan ASP.NET Core Identity tanpa paket non-Microsoft), pembaruan POCO `User` di `Server.Core` (`security_stamp`, `two_factor_enabled`, `pending_totp_secret_enc`, `last_totp_time_step`, `created_at`), konfigurasi Fluent API snake_case di `Server.Data`, dan migrasi `AddUserAuthFields` untuk SQLite (`Migrations/Sqlite`) dan PostgreSQL (`Migrations/Postgres`).
  - **Primitif Auth & Audit:** `PasswordHashingService` (PBKDF2 + dummy verification untuk mitigasi timing), `TotpService` (RFC 6238 HMAC-SHA1, 6 digit, periode 30 detik, jendela ±1 langkah, anti-replay berbasis `LastTotpTimeStep`, `otpauth://` URI, diverifikasi dengan 6 test vector resmi RFC 6238 Appendix B), `TotpSecretProtector` (`IDataProtector`), `LoginLockoutPolicy` (5 gagal -> kunci 15 menit via `TimeProvider`), serta `IAuditLogger`/`AuditLogger` di modul `Audit` untuk jejak audit append-only.
  - **Infrastruktur Keamanan:** cookie authentication `cakra.auth` (`HttpOnly`, `Secure`, `SameSite=Strict`, sliding expiration 8 jam, validasi `SecurityStamp` & `IsActive` di `ValidatePrincipal`, respons `401`/`403` `ProblemDetails` tanpa redirect 302), key ring DataProtection persisten di `%ProgramData%\Billing\keys` (dapat diatur via `Server:KeysDirectory`, diproteksi DPAPI di Windows), kebijakan otorisasi `CanOperate`/`CanManage`/`OwnerOnly` dengan `OwnerTwoFactorRequirement` (Owner tanpa 2FA aktif diblokir `403 two_factor_setup_required` di luar endpoint setup/verifikasi 2FA), proteksi Antiforgery (`X-XSRF-TOKEN` + cookie `cakra.antiforgery`) untuk seluruh aksi tulis `/api/*`, rate limiter per IP bawaan `Microsoft.AspNetCore.RateLimiting` pada `POST /api/auth/login`, Setup Gate `409 setupRequired` bila belum ada user, pemindahan `GET /api/system/info` ke `CanManage`, dan penambahan `GET /api/system/public-info` publik.
  - **Endpoint Auth & Users:** `GET /api/auth/antiforgery`, `GET /api/setup/status`, `POST /api/setup/owner` (aman konkuren lewat `SetupCoordinator` + sentinel PK `settings`), `POST /api/auth/login` (2 langkah TOTP + anti-replay + lockout + pesan generik), `POST /api/auth/logout`, `GET /api/auth/me`, `POST /api/auth/2fa/setup`, `POST /api/auth/2fa/verify`, `POST /api/auth/change-password`, CRUD `/api/users` (`GET`, `GET /{id}`, `POST`, `PUT /{id}`, `DELETE /{id}` nonaktif lunak) dengan aturan Admin tidak dapat mengelola Owner & Owner aktif terakhir terlindungi, serta `POST /api/users/{id}/reset-2fa` (`OwnerOnly`).
  - **Web (`src/Web`):** halaman `/setup`, `/login` (shadcn Form, validasi Zod, pesan generik, peringatan lockout, langkah 2FA), `/setup-2fa` (QR code SVG + kode manual + URI `otpauth` + form verifikasi), layout dashboard sidebar + topbar (username, peran, logout, pemilih bahasa `id`/`en`) + placeholder Beranda `/`, halaman manajemen pengguna `/users` (`CanManage`), halaman `/forbidden` (403), route guard per status setup/auth/2FA/peran, klien API (`credentials: 'include'`, `X-XSRF-TOKEN`, penanganan `401` global ke `/login`), serta 12 tes Vitest.
- **Paket baru (terverifikasi publisher resmi, stabil, terbit >2 minggu sebelum 14 Desember 2026):**
  - **NuGet:** tidak ada paket baru (seluruhnya memakai BCL & shared framework `Microsoft.AspNetCore.App`: `PasswordHasher<T>`, `IDataProtector`/DPAPI, Cookie Auth, Antiforgery, RateLimiting).
  - **npm (`src/Web`):** `react-router@8.5.3` (2026-11-24, `remix-run/react-router` — routing SPA & route guard), `react-hook-form@7.92.0` (2026-11-11, `react-hook-form` — form state untuk komponen shadcn `Form`), `@hookform/resolvers@7.0.9` (2026-11-24, `react-hook-form/resolvers` — integrasi Zod ke React Hook Form), `zod@4.6.7` (2026-10-12, `colinhacks/zod` — validasi skema form tipe-aman), `@tanstack/react-query@5.108.4` (2026-11-23, `TanStack/query` — state/cache server sesuai blueprint), `qrcode@1.5.4` (2024-08-05, `soldair/node-qrcode`) + `@types/qrcode@1.5.6` (2025-10-24, `DefinitelyTyped` — render QR SVG lokal untuk `otpauth://` tanpa layanan eksternal).
- **Keputusan/asumsi:**
  - Kontrak `Shared` tidak diubah (`UserRole` sudah tersedia).
  - `POST /api/setup/owner` otomatis masuk sebagai Owner baru (`requiresTwoFactorSetup: true`) agar alur `/setup -> /setup-2fa` langsung berlanjut tanpa login ganda.
  - Penambahan `POST /api/users/{id}/reset-2fa` berpolicy `OwnerOnly` untuk kebutuhan reset 2FA staf bila perangkat hilang sekaligus memverifikasi policy `OwnerOnly` secara nyata di HTTP.
  - Username dinormalisasi ke huruf kecil (`Trim().ToLowerInvariant()`) agar keunikan seragam di SQLite dan PostgreSQL.
- **Cara menguji manual:** bangun Web (`npm run build` di `src/Web`), jalankan `dotnet run --project src/Server.Api -e ASPNETCORE_ENVIRONMENT=Development`, buka `https://localhost:5443` (otomatis diarahkan ke `/setup`), buat akun Owner, aktifkan 2FA di `/setup-2fa`, logout, login ulang dengan TOTP, buat Operator di `/users`, lalu buktikan Operator ditolak `403` saat membuka `/users` atau memanggil `GET /api/users`.
- **Utang teknis / TODO:**
  - **Tahap 07–08:** modul `Devices` (pairing token, `Device` auth scheme, SignalR Hub, `CommandDispatcher` idempoten).
  - **Tahap 11:** penanganan kelas PC tanpa tarif (mis. `Console`).
  - **Tahap 14:** perluasan wizard `/setup` penuh (nama warnet, logo, tarif awal, DB, sertifikat, backup) & installer MSI.
  - **Tahap 18:** hash berantai pada `audit_log` dan halaman penampil audit.
  - **Tahap 23:** penambahan hash/tanda tangan pada `UpdateAvailable` (protokol v2).

Build .NET Debug dan Release lulus tanpa warning. Seluruh 266 tes .NET lulus (0 gagal, 0 dilewati); filter `Category!=Postgres` (263/263) dan `Category=Postgres` (3/3: 1 `Server.Data.Tests` + 2 `Server.Api.Tests`) lulus. Pemeriksaan `has-pending-model-changes` untuk SQLite dan PostgreSQL bersih. Coverlet mencatat cakupan baris `Server.Pricing` 97,86% (branch 91,50%), `Server.Api` 85,20% (branch 58,02%), dan modul `Server.Api.Modules.Auth` 89,14% (1.034/1.160 baris). Di `src/Web`, `npm run lint`, `npm test` (12/12), dan `npm run build` lulus. Uji jalan lokal nyata via `curl` terhadap `https://localhost:5443` berhasil untuk seluruh skenario wajib.

## [07] Devices & Pairing — SELESAI (14 Desember 2026)

- **Dibuat:**
  - **Skema & migrasi DB:** pembaruan POCO `Device` (`hostname`, `machine_fingerprint` + index `ix_devices_machine_fingerprint`, `created_at`, `revoked_at`) dan `PairingToken` (`max_uses`, `used_count`, `label`, `default_group_id` FK `SetNull`, `created_at`, `created_by`, `revoked_at`) di `Server.Core`, konfigurasi Fluent API snake_case di `Server.Data`, dan migrasi `AddDevicePairingFields` untuk SQLite (`Migrations/Sqlite`) dan PostgreSQL (`Migrations/Postgres`).
  - **Primitif Devices:** `PairingCodeGenerator` (8 karakter acak kriptografis dari 32 huruf/angka huruf besar tanpa karakter ambigu `0/O/1/I`), `DeviceSecretCrypto` (secret 32 byte Base64Url, hash SHA-256 hex, verifikasi constant-time `CryptographicOperations.FixedTimeEquals`), `MacAddressNormalizer` (kanonisasi ke `AA:BB:CC:DD:EE:FF` serta penolakan MAC nol/broadcast), `DeviceAuthHeaderParser` (`Authorization: Device <deviceId>:<deviceSecret>`), `IDeviceSessionTerminator`/`NoOpDeviceSessionTerminator` (hook untuk pemutusan SignalR di Tahap 08), `PairingCoordinator`, dan `IServerCertificateThumbprintProvider`.
  - **Lookup Lintas Modul:** `IPricingProfileLookup` + `GET /api/pricing/profiles` (`CanOperate`) di modul `Pricing` dan `IPolicyLookup` + `GET /api/policies` (`CanOperate`) di modul `Policies` agar modul `Devices` dan UI Grup PC tidak mengakses tabel modul lain secara langsung.
  - **Autentikasi `"Device"` & Pairing:** `DeviceAuthenticationHandler` berdampingan dengan `"Cookies"` (tanpa mengubah skema default dashboard), policy `DeviceAuthenticated`, `GET /api/devices/me` (`AuthenticationSchemes = "Device"`), pengecualian `ApiAntiforgeryMiddleware` khusus `POST /api/devices/pair` dengan rate limiter per IP `devices-pair-per-ip` dan Setup Gate aktif, klaim kuota token atomik (`ExecuteUpdateAsync` dalam transaksi), deteksi kloning disk image (`machineFingerprint` sama & MAC beda -> buat perangkat baru dengan nama unik), re-pair MAC sama dengan rotasi secret, serta `serverCertThumbprint`.
  - **CRUD & Pencabutan:** `GET/POST /api/pairing-tokens` + `POST /api/pairing-tokens/{id}/revoke` (`CanManage`), CRUD `/api/device-groups` (`GET` `CanOperate`, `POST/PUT/DELETE` `CanManage`; menolak hapus grup yang masih memiliki PC dengan `409 device_group_in_use`), CRUD `/api/devices` (`GET` `CanOperate`, `PUT` `CanManage`), dan `POST /api/devices/{id}/revoke` (`CanManage`, mengosongkan `token_hash`, mengisi `revoked_at`, memanggil `IDeviceSessionTerminator`, dan segera menolak auth `"Device"` dengan `401`). Seluruh aksi sensitif tercatat di `audit_log` tanpa membocorkan token mentah/hash/secret.
  - **Web (`src/Web`):** halaman `/devices` (`CanManage`: tabel PC, edit nama/grup, cabut akses, form pembuat token pairing dengan tampilan kode besar + perintah siap salin `ClientSetup.msi /qn SERVER=<host> TOKEN=<kode>`, riwayat & cabut token), halaman `/device-groups` (`CanManage`: daftar, tambah, ubah, hapus grup PC beserta kelas PC & lookup tarif/policy), menu sidebar & route guard `CanManage`, i18n `id`/`en`, serta tes Vitest baru (total 14/14 lulus).
- **Paket baru:** tidak ada paket NuGet maupun npm baru. Kontrak `Shared` tidak diubah.
- **Keputusan/asumsi:**
  - Penghapusan Grup PC menolak dengan `409 Conflict` (`device_group_in_use`) jika masih ada PC terdaftar pada grup tersebut agar PC tidak diam-diam kehilangan kelas/profil tarif; grup kosong dapat dihapus bersih (`204`).
  - Format MAC dinormalisasi ke huruf besar dipisah titik dua (`AA:BB:CC:DD:EE:FF`).
  - `serverCertThumbprint` membaca `Server:CertificateThumbprint` (mengembalikan `null` bila belum dikonfigurasi pada `TestServer`/dev cert lokal); CA internal & thumbprint sertifikat otomatis dilengkapi pada Tahap 14 dan dipakai pinning oleh `Client.Service` di Tahap 09.
- **Cara menguji manual:** bangun Web (`npm run build` di `src/Web`), jalankan `dotnet run --project src/Server.Api -e ASPNETCORE_ENVIRONMENT=Development`, masuk sebagai Admin/Owner, buka `/device-groups` untuk membuat grup `VIP`, buka `/devices` untuk membuat token pairing dan salin perintah `ClientSetup.msi`, uji `POST /api/devices/pair` dan `GET /api/devices/me` via `curl`, lalu uji pencabutan perangkat (`revoke`).
- **Utang teknis / TODO:**
  - **Tahap 08:** `ClientHub` (`[Authorize(AuthenticationSchemes = "Device")]`), `DashboardHub`, `ConnectionRegistry`, implementasi nyata `IDeviceSessionTerminator` (memutus koneksi SignalR saat revoke), `CommandDispatcher` idempoten, dan `DeviceWatchdog`.
  - **Tahap 09:** penyimpanan `deviceSecret` terenkripsi DPAPI (`LocalMachine`) dan pinning `serverCertThumbprint` di `Client.Service`.
  - **Tahap 11:** penanganan kelas PC tanpa tarif (mis. `Console`).
  - **Tahap 14:** pembuatan CA internal & sertifikat server otomatis, wizard `/setup` lengkap, dan installer MSI.
  - **Tahap 23:** penambahan hash/tanda tangan pada `UpdateAvailable` (protokol v2).

Build .NET Debug dan Release lulus tanpa warning. Seluruh 286 tes .NET lulus (0 gagal, 0 dilewati); filter `Category!=Postgres` (282/282) dan `Category=Postgres` (4/4: 1 `Server.Data.Tests` + 3 `Server.Api.Tests`) lulus. Pemeriksaan `has-pending-model-changes` untuk SQLite dan PostgreSQL bersih. Coverlet mencatat cakupan baris `Server.Pricing` 97,86% (branch 91,50%), `Server.Api` 86,67% (branch 61,90%), modul `Auth` 89,17%, dan modul `Devices` 89,01%. Di `src/Web`, `npm run lint`, `npm test` (14/14), dan `npm run build` lulus. Uji jalan lokal nyata via `curl` terhadap `https://localhost:5443` berhasil untuk seluruh skenario pairing, auth `"Device"`, deteksi kloning, dan revoke.

## [08] SignalR Hub, Heartbeat, dan Pengiriman Perintah — RENCANA (14 Desember 2026)

- **Keputusan arsitektur:**
  - Kontrak `Shared` (`IClientHub`, `IClientCallbacks`, `ServerCommand`, `HeartbeatReply`, `ProtocolConstants.HubRoute = "/hubs/client"`) tidak diubah.
  - SignalR server memakai pustaka bawaan `Microsoft.AspNetCore.App` (0 paket baru di `Server.Api`). Di `tests/Server.Api.Tests`, ditambahkan paket resmi `Microsoft.AspNetCore.SignalR.Client` `10.0.15` (Microsoft, terbit 10 November 2026, >2 minggu) untuk uji integrasi klien SignalR .NET nyata.
  - Seluruh waktu (grace disconnect 15 detik, timeout ack 10 detik, watchdog 20 detik, interval sweep 10 detik, kedaluwarsa perintah offline `Message` 5 menit) memakai `TimeProvider` yang disuntikkan (`CreateTimer` / `PeriodicTimer(period, timeProvider)`) agar deterministik dengan `FakeTimeProvider`.
  - Batas antarmodul dijaga dengan `ISessionHeartbeatService` di modul `Sessions` agar `ClientHub` tidak mengakses `DbSet<Session>` secara langsung.
  - Jalur `/hubs/*` ditambahkan ke `IsReservedNonSpaPath` di `Program.cs`.
- **Perubahan skema (`commands`, migrasi baru untuk SQLite dan PostgreSQL):**
  - Tambah kolom `attempts` (`int`, wajib, default 0) dan `error` (`varchar(512)`, opsional) pada `DeviceCommand` untuk melacak percobaan retry dan pesan error `CommandAck`.
- **Daftar Hub & Endpoint:**
  - SignalR `ClientHub` di `/hubs/client` (`AuthenticationSchemes = "Device"`): `OnConnectedAsync`, `OnDisconnectedAsync` (grace 15 detik), `Hello` (validasi `ProtocolVersion` & `DeviceId`, flush antrean `Pending`), `Heartbeat` (update `last_seen_at` + status + sesi aktif, balas `HeartbeatReply`), `CommandAck`, `TamperEvent` (status `Tamper` + audit + `AlertRaised`), dan penanganan aman pesan fase lanjut (`LoginRequest`, `LogoutRequest`, `ChatMessage`, `Telemetry`, `PrintEvent`).
  - SignalR `DashboardHub` di `/hubs/dashboard` (Cookie `CanOperate`, grup `"operators"`): push `DeviceStatusChanged`, `SessionChanged`, `AlertRaised`.
  - REST perintah (`CanOperate`, CSRF, audit log, idempoten via `commandId` opsional): `POST /api/devices/{id}/commands/{lock|unlock|message|restart|shutdown}` dan `GET /api/devices/{id}/commands`.
- **Layanan realtime:** `ConnectionRegistry`, `SignalRDeviceSessionTerminator` (mengganti `NoOpDeviceSessionTerminator` agar revoke langsung memutus koneksi SignalR aktif), `CommandDispatcher` (timeout ack 10 detik, retry maks 3x dengan `CommandId` sama, antrean offline + kedaluwarsa `Message` 5 menit), dan `DeviceWatchdog` (`BackgroundService` tiap 10 detik menandai `Offline` bila `last_seen_at > 20 detik`).
- **Urutan sub-tugas:**
  1. Pembaruan `DeviceCommand` (`attempts`, `error`) + migrasi SQLite & PostgreSQL + penambahan `Microsoft.AspNetCore.SignalR.Client` `10.0.15` untuk tes.
  2. `ConnectionRegistry`, `DeviceStatusMapper`, `ISessionHeartbeatService` (modul `Sessions`), dan tes unit dengan `FakeTimeProvider`.
  3. `DashboardHub`, `IDashboardNotifier`, `ClientHub`, `SignalRDeviceSessionTerminator`, `DeviceWatchdog`, dan konfigurasi SignalR di `Program.cs`.
  4. `CommandDispatcher` (retry, timeout, idempotensi, antrean offline & expiry) + endpoint REST `POST /api/devices/{id}/commands/{lock|unlock|message|restart|shutdown}` & `GET /api/devices/{id}/commands` + tes unit.
  5. Suite tes integrasi SignalR & REST (`WebApplicationFactory` SQLite HTTPS) + tes integrasi PostgreSQL (`Category=Postgres`).
  6. Verifikasi penuh (build Debug/Release, seluruh tes & cakupan, uji jalan lokal nyata dengan klien SignalR + `curl`, pembaruan dokumen, push & cek CI).
