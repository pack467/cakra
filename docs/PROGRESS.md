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
