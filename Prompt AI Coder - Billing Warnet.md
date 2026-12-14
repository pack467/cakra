# Paket Prompt AI Coder: Software Billing Warnet Modern

Turunan dari `Blueprint Teknis Software Billing Warnet.md`. Dokumen ini berisi prompt siap tempel untuk AI coder (Cursor, Claude Code, Copilot, Antigravity, dsb.), disusun tahap demi tahap dari repo kosong sampai rilis.

---

## Cara memakai dokumen ini

1. **Taruh blueprint di repo** sebagai `docs/blueprint.md`. AI harus bisa membacanya.
2. **Awali setiap sesi baru** dengan menempel **PROMPT 00 (Konteks Induk)**. Isinya aturan yang berlaku di semua tahap.
3. **Kerjakan satu prompt tahap per sesi/PR**, urut sesuai nomor. Jangan loncat. Tiap tahap bergantung pada tahap sebelumnya.
4. **Jangan lanjut** sebelum semua poin "Kriteria selesai" terpenuhi dan test hijau.
5. Setelah tiap tahap, minta AI memperbarui `docs/PROGRESS.md` (lihat format di Prompt 00).
6. Bila hasil AI melenceng, pakai **Prompt Perbaikan** atau **Prompt Review** di bagian akhir.

> Tips: bila tahap terlalu besar untuk satu sesi, minta AI "kerjakan bagian A dulu, berhenti, tunggu konfirmasi saya".

### Peta tahap

| Fase | Prompt | Isi |
|---|---|---|
| 0 Fondasi | 01–05 | Monorepo & CI, kontrak bersama, mesin tarif, database, kerangka server |
| 1 MVP | 06–14 | Auth, pairing, SignalR, Client.Service, Client.Shell, sesi & billing, dashboard operator, kasir, installer |
| 2 Operasional | 15–19 | Member & ledger, paket & kupon, shift & kas, audit & peran, laporan |
| 3 Keamanan & skala | 20–25 | Anti-tamper, blokir app/situs, chat & remote, auto-update, instalasi massal, simulator & chaos test |
| 4 Pembeda | 26–31 | Relay cloud & QRIS, portal member, Telegram, launcher, dashboard owner, WoL/print/telemetri |
| 5 Bisnis | 32–34 | Sinkron multi-cabang, lisensi, backup cloud |
| Rilis | 35 | Hardening & checklist rilis |

---

## PROMPT 00 — Konteks Induk (tempel di awal SETIAP sesi)

```text
Kamu adalah senior software engineer yang membangun "Software Billing Warnet Modern".
Spesifikasi lengkap ada di docs/blueprint.md. Baca dulu bagian yang relevan sebelum menulis kode.
Progres terakhir ada di docs/PROGRESS.md. Baca juga.

## Stack (WAJIB, jangan diganti tanpa izin saya)
- Bahasa backend & klien: C# di .NET 10 (LTS). Nullable reference types ON, TreatWarningsAsErrors ON.
- Server: ASP.NET Core, modular monolith, bisa jalan sebagai Windows Service (UseWindowsService).
- Realtime: SignalR (WebSocket).
- Database: EF Core. SQLite (mode WAL) default; PostgreSQL sebagai provider alternatif.
- Web UI (dashboard operator/owner, lock screen): React + TypeScript + Vite + Tailwind + shadcn/ui, i18n (id & en) via react-i18next.
- Klien Windows: Client.Service (Worker Service, jalan sebagai SYSTEM), Client.Shell (WPF + WebView2), Client.Updater.
- Installer: WiX Toolset (MSI).
- Test: xUnit + FluentAssertions; FsCheck untuk property-based test; Testcontainers untuk PostgreSQL; Vitest + Testing Library untuk web.
- OS klien target: Windows 10/11 64-bit saja.

## Prinsip yang TIDAK BOLEH dilanggar
1. Server adalah sumber kebenaran untuk waktu, saldo, dan tarif. Klien hanya menampilkan & menjalankan perintah.
2. Uang = ledger append-only. Tidak ada kolom saldo yang di-UPDATE. Koreksi = entri pembalik.
3. Uang disimpan sebagai `long` rupiah (tipe `Money`). DILARANG float/double/decimal untuk uang.
4. Waktu disimpan UTC (`DateTimeOffset`). Akses waktu selalu lewat `TimeProvider` yang di-inject (agar bisa dites). Jangan memanggil DateTime.Now langsung.
5. Listrik mati & jaringan putus adalah kejadian normal: setiap fitur harus punya perilaku jelas saat itu terjadi.
6. Semua aksi sensitif (uang, tarif, pengaturan, hapus/void, remote) tercatat di audit_log.
7. Fitur privasi (lihat layar, remote) wajib menampilkan indikator di PC klien dan tercatat di audit.
8. Setiap perintah server→klien membawa `commandId` (GUID) untuk idempotensi dan menunggu ack.

## Struktur repo (monorepo)
/src
  Shared/            -> kontrak protokol, DTO, Money, enum (dipakai server & klien)
  Server.Core/       -> domain & logika bisnis per modul (tanpa ASP.NET, tanpa EF)
  Server.Pricing/    -> mesin tarif, library murni
  Server.Data/       -> EF Core DbContext, konfigurasi entitas, migrasi
  Server.Api/        -> ASP.NET Core host, endpoint REST, SignalR hub, Windows Service
  Client.Service/    -> service Windows di PC klien
  Client.Shell/      -> WPF + WebView2 (lock screen, timer, chat, launcher)
  Client.Updater/    -> pengunduh & penerap update
  Web/               -> React app (dashboard + halaman lock screen)
/tests               -> satu proyek test per proyek src (mis. Server.Pricing.Tests)
/tools               -> ClientSimulator, skrip
/installer           -> WiX: Server.msi, Client.msi
/docs                -> blueprint.md, PROGRESS.md, adr/, panduan-operator/

## Modul server (batas tegas; satu folder per modul di Server.Core dan Server.Api)
Auth&Roles, Devices, Sessions, Pricing, Members&Wallet, POS&Inventory, Shifts&Cash,
Reports, Policies, Updates, Notifications, Audit, Licensing.
Modul TIDAK boleh mengakses tabel modul lain secara langsung; pakai interface/service publik modul tsb.

## Konvensi kode
- Nama kode, tabel, kolom: bahasa Inggris. Teks UI: lewat file i18n (id default, en). Komentar boleh Indonesia.
- Tabel & kolom snake_case di DB (sesuai blueprint bagian 7).
- Async di semua I/O, CancellationToken diteruskan.
- Logging terstruktur (Serilog) ke file bergulir + console. Jangan log PIN, password, token.
- Konfigurasi lewat appsettings + Options pattern; rahasia dienkripsi DPAPI.
- Commit: Conventional Commits (feat:, fix:, test:, chore:, docs:).

## Cara kerja untuk setiap tugas
1. Baca blueprint & PROGRESS.md. Ringkas apa yang akan kamu buat dalam ≤10 poin, termasuk file yang akan dibuat/diubah.
2. Bila ada hal ambigu yang memengaruhi desain, TANYA dulu. Bila kecil, pilih default paling sederhana dan catat asumsinya.
3. Tulis test lebih dulu untuk logika uang/waktu/tarif/state machine.
4. Implementasi sekecil mungkin yang memenuhi kriteria. Jangan menambah fitur di luar tahap ini.
5. Jalankan `dotnet build`, `dotnet test`, dan (bila ada web) `npm run build && npm test`. Perbaiki sampai hijau.
6. Perbarui docs/PROGRESS.md dengan format:
   ## [Nomor Tahap] Nama tahap — SELESAI (tanggal)
   - Dibuat: ...
   - Keputusan/asumsi: ...
   - Cara menguji manual: ...
   - Utang teknis / TODO: ...
7. Laporkan ringkas: apa yang dibuat, cara menjalankan, hasil test, sisa pekerjaan.

## Definition of Done (berlaku di semua tahap)
- Build & semua test hijau, tidak ada warning.
- Ada test untuk logika baru.
- Ada audit log bila menyentuh uang/pengaturan.
- Semua teks UI lewat i18n.
- PROGRESS.md diperbarui.

Konfirmasi bahwa kamu paham dengan membalas "SIAP" lalu tunggu instruksi tahap.
```

---

# FASE 0 — FONDASI

## PROMPT 01 — Monorepo, solusi .NET, dan CI

```text
TAHAP 01: Buat kerangka monorepo dan CI.

Tugas:
1. Buat solution `Billing.sln` dengan proyek sesuai struktur di Konteks Induk:
   - Class library: Shared, Server.Core, Server.Pricing, Server.Data
   - ASP.NET Core empty: Server.Api
   - Worker Service: Client.Service
   - WPF app: Client.Shell
   - Console app: Client.Updater, tools/ClientSimulator
   - Test xUnit untuk setiap proyek di atas di /tests
2. Directory.Build.props di root: TargetFramework net10.0 (WPF: net10.0-windows), Nullable enable,
   ImplicitUsings enable, TreatWarningsAsErrors true, LangVersion latest, analyzers (.NET analyzers level recommended).
3. Directory.Packages.props (Central Package Management) untuk versi NuGet.
4. Referensi proyek:
   Server.Core -> Shared, Server.Pricing
   Server.Data -> Server.Core
   Server.Api -> Server.Core, Server.Data, Server.Pricing, Shared
   Client.Service, Client.Shell, Client.Updater -> Shared
   Server.Pricing TIDAK boleh mereferensi proyek apa pun selain BCL.
5. Buat /src/Web dengan Vite React TS, Tailwind, shadcn/ui init, react-i18next (locales/id.json, locales/en.json),
   ESLint + Prettier, Vitest. Satu halaman "Hello" yang teksnya dari i18n.
6. .editorconfig, .gitignore (.NET + Node), README.md root (cara build), docs/PROGRESS.md kosong dengan judul,
   docs/adr/0001-stack.md (ringkas keputusan stack dari blueprint bagian 1).
7. GitHub Actions `.github/workflows/ci.yml` di runner windows-latest:
   restore -> build -> test (dotnet) ; npm ci -> lint -> test -> build (Web). Upload hasil test sebagai artifact.
8. Satu test dummy per proyek test supaya pipeline hijau.

Kriteria selesai:
- `dotnet build` dan `dotnet test` hijau dari root.
- `npm run build` dan `npm test` hijau di src/Web.
- Workflow CI valid (sintaks benar).
- Tidak ada logika bisnis di tahap ini.
```

## PROMPT 02 — Kontrak bersama (Shared)

```text
TAHAP 02: Implementasi proyek Shared: tipe dasar dan kontrak protokol klien–server.
Rujukan: blueprint bagian 4.2, 5.2, 5.3, 6.

Tugas:
1. `Money` (readonly record struct) berbasis `long` rupiah:
   - operator +, -, perbandingan, `Zero`, `FromRupiah(long)`, `ToString()` format "Rp 12.500" (culture id-ID).
   - Tidak ada konversi implisit dari/ke double/decimal. Overflow -> checked arithmetic.
2. Enum: DeviceStatus (Offline, Locked, InUse, Expiring, Maintenance, Tamper),
   ClientSessionState (Booting, Locked, Authenticating, Active, Paused, Expiring, Closing, Offline, Maintenance),
   SessionStatus (Active, Paused, Recovering, Closed), LedgerKind (TopUp, Bonus, SessionCharge, Purchase, Refund, Reversal, Adjustment),
   UserRole (Operator, Admin, Owner).
3. Kontrak protokol SignalR sebagai record (namespace Shared.Protocol):
   - Klien -> Server: Hello(DeviceId, ClientVersion, Hostname, MacAddress), Heartbeat(DeviceId, ClientState, MonotonicUptimeMs),
     LoginRequest(Username, Pin), LogoutRequest, ChatMessage(Text), Telemetry(...), TamperEvent(Kind, Detail),
     PrintEvent(Pages, Printer, Document), CommandAck(CommandId, Success, Error?).
   - Server -> Klien: semua turunan dari `ServerCommand { Guid CommandId; DateTimeOffset IssuedAt; }`:
     SessionStart, SessionExtended, SessionEnd, Lock, Unlock, Message, Shutdown, Restart, PolicyUpdate,
     UpdateAvailable, RemoteSessionRequest.
   - HeartbeatReply(ServerTimeUtc, SessionInfo?) di mana SessionInfo berisi SessionId, StartedAt, RemainingSeconds?, BalanceRupiah?, MemberName?.
4. Interface tipe-aman SignalR: `IClientHub` (method yang dipanggil klien ke server) dan `IClientCallbacks`
   (method yang dipanggil server ke klien). Nama method = nama pesan di blueprint 5.2.
5. Konstanta: HubRoute = "/hubs/client", HeartbeatIntervalSeconds = 5, ProtocolVersion = 1.
6. Serialisasi: System.Text.Json dengan polymorphic `[JsonDerivedType]` untuk ServerCommand.
7. Test: aritmetika Money (termasuk overflow), format rupiah, round-trip JSON semua pesan.

Kriteria selesai:
- Shared tidak bergantung pada ASP.NET atau WPF (hanya paket SignalR client abstraction bila perlu).
- Semua test hijau.
```

## PROMPT 03 — Mesin tarif (library murni + golden test)

```text
TAHAP 03: Implementasi Server.Pricing. Ini bagian paling kritis untuk uang; kerjakan dengan teliti.
Rujukan: blueprint bagian 6.

Kontrak inti (wajib persis):
public interface IPricingEngine
{
    Quote Estimate(PricingContext ctx, DateTimeOffset start, DateTimeOffset end);
    RemainingTime RemainingFor(PricingContext ctx, Money balance, DateTimeOffset now);
}

Model:
- PricingContext: PcClass (Regular/VIP/Console), MemberLevel?, ActivePackage?, Coupon?, TimeZone (default "SE Asia Standard Time"/WIB),
  daftar PricingRule dari profil.
- PricingRule (abstract) dengan Priority (int) dan turunan:
  HourlyRate(PcClass, Money perHour), TimeBand(nama, hari-hari dalam minggu, jamMulai, jamSelesai, PcClass, Money perHour)
  -> termasuk band yang melewati tengah malam (22:00–06:00),
  BillingUnit(menit per unit: 1, 5, 15, atau blok), RoundingMode(Up/Nearest), MinimumCharge(Money),
  Package(nama, durasi, harga, jam berlaku, kedaluwarsa), NightPackage, MemberDiscount(level, persen),
  CouponRule(kode, persen/nominal, kuota, masa berlaku), TopUpBonus(minimal, bonus).
- Quote: Total (Money), rincian baris (segmen waktu, tarif, subtotal, diskon), aturan yang diterapkan.
- RemainingTime: sisa durasi yang bisa dibeli dengan saldo pada tarif berlaku mulai `now`.

Aturan kalkulasi (deterministik, tulis di XML doc):
1. Pecah rentang [start,end) menjadi segmen sesuai pita waktu (waktu lokal WIB, tapi input/output UTC).
2. Tiap segmen pakai tarif dengan Priority tertinggi yang cocok; seri -> ID aturan terkecil.
3. Hitung biaya per menit pakai aritmetika integer: biaya = perHour * menit / 60, sisa pembagian ditangani konsisten
   (akumulasi dalam "rupiah×60" lalu dibagi di akhir, bulatkan ke atas ke rupiah).
4. Terapkan BillingUnit (pembulatan durasi) SEBELUM menghitung biaya.
5. Paket menggantikan tarif per jam selama masa paket; kelebihan di luar paket ditagih tarif normal.
6. Urutan diskon: paket -> diskon member -> kupon. Diskon persen dibulatkan ke bawah (menguntungkan pelanggan).
7. MinimumCharge diterapkan paling akhir.
8. Hasil tidak pernah negatif.

Test (Server.Pricing.Tests) — wajib:
- Golden tests berbasis tabel (xUnit Theory / file JSON di tests/golden/*.json) minimal 40 kasus, mencakup:
  tarif dasar, pembulatan per menit/5 menit/blok, tarif minimum, lintas pita siang->malam, lintas tengah malam,
  akhir pekan, happy hour, paket penuh, paket + kelebihan, paket kedaluwarsa, diskon member, kupon kedaluwarsa/habis,
  kombinasi diskon, durasi 0, durasi 1 detik, sesi 24 jam+, pergantian tanggal.
- Property-based (FsCheck):
  a) biaya tidak pernah turun ketika durasi bertambah (monoton),
  b) biaya ≥ 0,
  c) Estimate(start, mid) + Estimate(mid, end) ≥ ... (catat bila tidak berlaku karena pembulatan, dan uji sifat yang benar),
  d) RemainingFor(balance) lalu Estimate dengan durasi itu ≤ balance.
- Tidak ada akses jam sistem; semua waktu dari parameter.

Kriteria selesai:
- Server.Pricing tanpa dependensi selain BCL.
- Semua test hijau; cakupan baris > 90% untuk proyek ini (tambahkan coverlet).
- Buat docs/pricing-rules.md yang menjelaskan urutan dan contoh perhitungan dalam bahasa Indonesia untuk owner.
```

## PROMPT 04 — Lapisan data (EF Core, skema, migrasi)

```text
TAHAP 04: Implementasi Server.Data. Rujukan: blueprint bagian 7.

Tugas:
1. Entitas domain di Server.Core (POCO, tanpa atribut EF) untuk semua tabel blueprint bagian 7:
   devices, device_groups, members, wallets, ledger_entries, sessions, pricing_profiles, pricing_rules, products,
   sales, sale_items, shifts, coupons, policies, audit_log.
   Tambahkan tabel pendukung: users (operator/admin/owner: id, username, password_hash, role, totp_secret_enc, is_active,
   failed_attempts, locked_until), member_levels(id, name, discount_percent), product_categories(id, name),
   pairing_tokens(id, token_hash, expires_at, used_at), commands(id, device_id, type, payload_json, issued_at, acked_at, status),
   settings(key, value_json).
2. BillingDbContext di Server.Data dengan konfigurasi Fluent API per entitas (IEntityTypeConfiguration), satu file per entitas,
   dikelompokkan per modul. Konvensi snake_case untuk nama tabel & kolom.
3. Money disimpan sebagai INTEGER (value converter). DateTimeOffset disimpan UTC (converter untuk SQLite).
4. ledger_entries: append-only. Override SaveChanges untuk MELEMPAR exception bila ada LedgerEntry yang Modified/Deleted.
   Sama untuk audit_log.
5. Index: devices(mac) unik, members(username) unik, sessions(device_id, status), ledger_entries(wallet_id, created_at),
   audit_log(created_at), coupons(code) unik.
6. Concurrency token (row version / kolom `version` integer) pada sessions, products(stock), shifts.
7. Dua provider: SQLite (Data Source=billing.db; aktifkan PRAGMA journal_mode=WAL, foreign_keys=ON, busy_timeout=5000 saat koneksi dibuka)
   dan PostgreSQL. Pemilihan via konfigurasi `Database:Provider`. Migrasi terpisah per provider
   (Server.Data.Migrations.Sqlite dan .Postgres, atau folder terpisah).
8. Seeder data awal (idempoten): member level default, profil tarif "Default" (Regular Rp5.000/jam, VIP Rp8.000/jam), grup PC "Reguler".
9. Repository TIDAK perlu; pakai DbContext langsung di service modul, tapi tiap modul hanya menyentuh DbSet miliknya.
10. Test integrasi: SQLite in-memory/file sementara DAN PostgreSQL via Testcontainers (skip otomatis bila Docker tidak ada):
    - migrasi berjalan dari nol,
    - update/delete ledger entry melempar exception,
    - saldo = SUM(amount) per wallet,
    - concurrency conflict terdeteksi.

Kriteria selesai:
- `dotnet ef migrations` untuk kedua provider sukses; test integrasi hijau.
- Tidak ada kolom "balance" yang bisa diubah di mana pun.
```

## PROMPT 05 — Kerangka Server.Api

```text
TAHAP 05: Kerangka host server.

Tugas:
1. Server.Api Program.cs:
   - UseWindowsService() (tetap bisa jalan sebagai console saat development).
   - Kestrel HTTPS di port konfigurasi (default 5443) + HTTP 5080 redirect.
   - Serilog (file bergulir di %ProgramData%\Billing\logs, retensi 14 hari).
   - Registrasi modul via extension method per modul: services.AddDevicesModule(), app.MapDevicesEndpoints(), dst.
     Buat kerangka kosong untuk 13 modul di blueprint 5.1 (folder + extension method + README.md modul satu paragraf).
   - DbContext + migrasi otomatis saat start (dengan backup file DB SQLite sebelum migrasi).
   - TimeProvider.System terdaftar sebagai singleton.
   - ProblemDetails untuk error, validasi request dengan FluentValidation.
   - Health check /health (DB + uptime).
   - OpenAPI/Swagger di Development.
   - Sajikan static file hasil build src/Web (wwwroot) dengan fallback ke index.html.
2. Opsi konfigurasi tipe-aman: ServerOptions (nama warnet, port, offline policy, recovery window 3 menit, offline grace 10 menit).
3. Endpoint uji: GET /api/system/info (versi, waktu server UTC, provider DB).
4. Integration test dengan WebApplicationFactory: /health 200, /api/system/info benar.

Kriteria selesai:
- `dotnet run --project src/Server.Api` membuka https://localhost:5443 dan menampilkan halaman Web.
- Test hijau.
```

---

# FASE 1 — MVP

## PROMPT 06 — Auth & Roles (dashboard)

```text
TAHAP 06: Modul Auth&Roles. Rujukan: blueprint bagian 8.

Tugas:
1. Login dashboard dengan username + password. Hash Argon2id (Konscious.Security.Cryptography) atau PasswordHasher ASP.NET Identity (PBKDF2) — pilih satu, catat di ADR.
2. Session cookie HttpOnly, Secure, SameSite=Strict + antiforgery untuk aksi tulis. (Bukan JWT di localStorage.)
3. Peran: Operator, Admin, Owner. Policy authorization: "CanOperate" (semua), "CanManage" (Admin, Owner), "OwnerOnly".
4. Rate limiting & lockout: 5 gagal -> kunci 15 menit; rate limiter per IP pada endpoint login.
5. 2FA TOTP untuk Owner (wajib), opsional untuk peran lain. Secret disimpan terenkripsi (DPAPI via IDataProtector).
6. Endpoint: POST /api/auth/login, POST /api/auth/logout, GET /api/auth/me, POST /api/auth/2fa/setup, POST /api/auth/2fa/verify,
   CRUD /api/users (CanManage; Admin tidak bisa membuat Owner).
7. Setup awal: bila belum ada user, semua request diarahkan ke /setup (dikerjakan di Tahap 14), sediakan endpoint POST /api/setup/owner yang hanya bisa dipanggil sekali.
8. Web: halaman login (shadcn Form), layout dashboard dengan sidebar & topbar, route guard per peran, i18n.
9. Test: lockout, peran tidak cukup -> 403, 2FA wajib untuk owner, setup owner hanya sekali.

Kriteria selesai: bisa login di browser, logout, dan halaman terlindungi sesuai peran.
```

## PROMPT 07 — Devices & Pairing

```text
TAHAP 07: Modul Devices dan pairing PC klien. Rujukan: blueprint 8 (Pairing), 10 (Klien).

Alur pairing:
1. Admin membuat token pairing di dashboard (6–8 karakter, sekali pakai atau multi-pakai dengan kuota, kedaluwarsa default 24 jam). Simpan hash-nya.
2. Klien memanggil POST /api/devices/pair { token, mac, hostname, clientVersion, machineFingerprint }.
3. Server memvalidasi token, membuat/menemukan device (berdasarkan fingerprint+MAC; jika image hasil kloning punya fingerprint sama
   tapi MAC berbeda, buat device baru), menghasilkan device secret acak 32 byte, menyimpan HASH-nya di devices.token_hash,
   dan mengembalikan { deviceId, deviceSecret, serverCertThumbprint }.
4. Klien menyimpan deviceSecret terenkripsi DPAPI (LocalMachine) dan memakainya untuk autentikasi SignalR (header Authorization: Device <id>:<secret>).
5. Custom AuthenticationHandler "Device" untuk hub klien.

Tugas lain:
- CRUD device & device group (nama, grup, kelas PC, profil tarif, policy), cabut device (revoke -> token invalid, koneksi diputus).
- Web: halaman "PC" (tabel device, tombol buat token pairing dengan tampilan kode besar + perintah msiexec siap salin:
  `ClientSetup.msi /qn SERVER=<ip> TOKEN=<kode>`), halaman "Grup PC".
- Audit log untuk buat token, pairing, revoke.
- Test: token kedaluwarsa/terpakai ditolak, secret salah ditolak, revoke memutus akses.

Kriteria selesai: pairing berhasil via curl/test, device muncul di dashboard.
```

## PROMPT 08 — SignalR Hub, heartbeat, dan pengiriman perintah

```text
TAHAP 08: Hub realtime klien dan mekanisme perintah. Rujukan: blueprint 3, 5.2, 5.3.

Tugas:
1. ClientHub : Hub<IClientCallbacks> di route Shared.HubRoute, [Authorize(AuthenticationSchemes="Device")].
   - OnConnected: tandai device online, simpan connectionId (ConnectionRegistry in-memory, thread-safe), update ip & last_seen_at.
   - OnDisconnected: tandai offline setelah grace 15 detik (hindari kedip status saat reconnect).
   - Hello: validasi ProtocolVersion, simpan client_version.
   - Heartbeat: update last_seen_at device & sesi aktif; balas HeartbeatReply berisi waktu server UTC dan info sesi.
2. DashboardHub untuk browser (cookie auth): push `DeviceStatusChanged`, `SessionChanged`, `AlertRaised` ke grup "operators".
3. CommandDispatcher:
   - SendAsync(deviceId, ServerCommand) -> simpan ke tabel commands (status Pending), kirim, tunggu CommandAck dengan timeout 10 detik,
     retry maksimal 3 kali dengan commandId SAMA. Status: Pending/Acked/Failed/Expired.
   - Perintah tertunda untuk device offline dikirim ulang saat device terhubung (kecuali sudah expired, mis. Message > 5 menit).
   - Klien wajib idempoten: menyimpan N commandId terakhir yang sudah dieksekusi.
4. Endpoint REST untuk dashboard: POST /api/devices/{id}/commands/{lock|unlock|message|restart|shutdown} -> pakai dispatcher, audit log.
5. Background service DeviceWatchdog: tiap 10 detik tandai device offline bila last_seen_at > 20 detik.
6. Test integrasi dengan klien SignalR .NET di test: connect dengan secret valid/invalid, heartbeat memperbarui last_seen,
   perintah di-ack, perintah duplikat tidak dieksekusi dua kali (mock klien).

Kriteria selesai: klien test bisa terhubung, dashboard menerima event status realtime.
Target: perintah sampai ke klien < 500 ms di LAN.
```

## PROMPT 09 — Client.Service (koneksi, state machine, antrean offline)

```text
TAHAP 09: Client.Service di PC klien. Rujukan: blueprint 4.1, 4.2, 4.5.

Tugas:
1. Worker Service dengan UseWindowsService, berjalan sebagai LocalSystem. Konfigurasi di %ProgramData%\Billing\client.json
   (ServerUrl, DeviceId; secret di file terpisah terenkripsi DPAPI LocalMachine).
2. Pairing pertama: bila belum ada deviceSecret, baca SERVER & TOKEN dari konfigurasi installer lalu panggil /api/devices/pair.
   Hitung machineFingerprint dari MachineGuid registry + MAC utama.
3. ServerConnection: HubConnection dengan WithAutomaticReconnect (backoff 0,2,5,10,30 detik lalu terus 30 detik), validasi sertifikat
   server dengan thumbprint hasil pairing (pinning, bukan menerima semua sertifikat).
4. Heartbeat tiap 5 detik. Hitung offset waktu server: serverTime - (waktu lokal monotonik via Stopwatch). Timer sesi dihitung dari
   offset ini + Stopwatch, BUKAN DateTime.Now, supaya mengubah jam Windows tidak berpengaruh.
5. SessionStateMachine (pakai library Stateless atau implementasi eksplisit) dengan state di Shared.ClientSessionState dan transisi:
   Booting->Locked, Locked->Authenticating->Active, Active->Paused/Expiring, Expiring->Active (bila diperpanjang), *->Closing->Locked,
   *->Offline (koneksi putus), Offline->state sebelumnya (tersambung), *->Maintenance (perintah teknisi).
   Transisi ilegal dicatat & diabaikan. State machine harus 100% dites unit.
6. Kebijakan offline (dari server, default "GraceThenLock" N=10 menit): Active + Offline -> lanjut sampai N menit lalu Lock;
   opsi "LockImmediately" dan "ContinueAndReconcile".
7. EventQueue persisten (file JSON lines atau SQLite lokal di %ProgramData%) untuk event yang gagal terkirim saat offline; flush saat tersambung.
8. CommandExecutor: Lock, Unlock, Message (teruskan ke Shell), Shutdown/Restart (pakai API Windows, dengan jeda & pemberitahuan 10 detik),
   simpan 200 commandId terakhir untuk idempotensi, kirim CommandAck.
9. IPC ke Shell lewat Named Pipe "Billing.Shell" dengan PipeSecurity: hanya SYSTEM dan grup user kiosk. Protokol: JSON per baris,
   pesan: StateChanged, TimerUpdate (sisa detik, saldo), ShowMessage, LoginRequest (dari Shell), LogoutRequest.
10. Peluncuran Shell di sesi user aktif: WTSGetActiveConsoleSessionId + WTSQueryUserToken + CreateProcessAsUser (P/Invoke via CsWin32).
    Pantau proses Shell; bila mati, luncurkan ulang dalam ≤ 3 detik dan kirim TamperEvent "ShellKilled".
11. Test: state machine, offset waktu (simulasi perubahan jam), antrean offline, idempotensi command. Bagian Windows API diisolasi
    di balik interface agar logika bisa dites tanpa Windows service.

Kriteria selesai: menjalankan Client.Service sebagai console di mesin dev, ia pairing, terhubung, muncul online di dashboard,
dan tombol Lock/Unlock di dashboard di-ack (log terlihat).
```

## PROMPT 10 — Client.Shell (lock screen WPF + WebView2)

```text
TAHAP 10: Client.Shell. Rujukan: blueprint 4.1, 4.3 (lapisan 2 & fallback), 9 (Lock screen).

Tugas:
1. WPF app tanpa border, satu jendela per monitor, layar penuh, Topmost saat Locked. Saat Active: jendela kecil timer (overlay pojok,
   bisa diperkecil) + akses launcher.
2. Konten UI berupa halaman React dari src/Web (route /client/lock, /client/overlay) yang di-bundle lokal ke folder Shell
   (bukan dimuat dari server, supaya tetap tampil saat offline). Komunikasi WPF<->web via WebView2 postMessage dengan skema pesan bertipe.
3. Halaman lock screen: logo & warna tema warnet (dari server, cache lokal), jam, form login member (username + PIN, keypad besar),
   tombol "Panggil operator", pilihan bahasa id/en, status koneksi. Mode tamu: tampilkan "Hubungi kasir untuk membuka PC".
4. Overlay sesi: sisa waktu (atau waktu berjalan untuk sesi postpaid), saldo, tombol logout, notifikasi peringatan 10 & 1 menit.
5. Terhubung ke Client.Service lewat Named Pipe; reconnect otomatis. Shell tidak pernah bicara langsung ke server.
6. Shell tidak menghitung waktu sendiri; hanya menampilkan TimerUpdate dari Service (interpolasi lokal antar update boleh).
7. Pembatas dasar (lapisan lengkap di Tahap 20): saat Locked, cegah Alt+F4 menutup jendela, tangkap fokus kembali bila hilang.
8. Test: komponen React (Vitest) untuk lock screen & overlay; uji parsing pesan pipe.

Kriteria selesai: di mesin dev, Lock dari dashboard memunculkan lock screen penuh, Unlock menyembunyikannya, timer tampil.
```

## PROMPT 11 — Sesi & billing (server)

```text
TAHAP 11: Modul Sessions + integrasi Pricing. Rujukan: blueprint 5.3, 5.4, 6.

Jenis sesi MVP:
- Prepaid tamu: operator menjual durasi/nominal (mis. Rp5.000) -> sesi dengan batas.
- Postpaid tamu: buka tanpa batas, bayar di akhir.
- Member: login dari lock screen, dipotong dari wallet (wallet penuh di Tahap 15; di tahap ini buat interface IWalletService dengan implementasi sementara).

Tugas:
1. SessionService:
   - StartSession(deviceId, type, memberId?, prepaidAmount?/duration?, operatorId) -> started_at = waktu server, kirim SessionStart.
     Tolak bila device sudah punya sesi aktif (cek dengan concurrency token / unique partial index sessions(device_id) where status in Active,Paused,Recovering).
   - ExtendSession (tambah waktu/nominal) -> SessionExtended.
   - EndSession(reason: Logout, Expired, OperatorClosed, PowerLoss) -> ended_at, hitung biaya via IPricingEngine.Estimate, simpan `charged`,
     kirim SessionEnd + Lock. Postpaid -> buat tagihan untuk kasir.
     Catatan wajib: tangani kasus kelas PC yang belum punya tarif di profil (mis. `Console`, di mana `IPricingEngine.Estimate` melempar
     `InvalidOperationException`) supaya sesi tidak gagal dimulai diam-diam dan sesi yang terlanjur aktif tetap bisa ditutup dengan aman
     (tolak saat `StartSession`/`MoveSession` jika tarif kelas PC belum diatur; jika terjadi saat `EndSession`, catat audit/anomali dan tutup sesi secara terkendali).
   - MoveSession(fromDevice, toDevice) (pindah PC) -> tutup segmen lama, lanjutkan di PC baru dengan tarif kelas PC baru.
   - Pause/Resume (opsional per kebijakan).
2. SessionTicker (BackgroundService tiap 5 detik): hitung sisa waktu tiap sesi prepaid/member via RemainingFor; kirim peringatan di 10 & 1 menit;
   EndSession(Expired) saat habis. Perhitungan SELALU dari waktu server.
3. Pemulihan listrik mati (blueprint 5.4): saat server start, semua sesi Active -> Recovering. Bila klien tersambung dalam RecoveryWindow (3 menit)
   -> lanjutkan, dan jeda (last_seen_at sampai reconnect) TIDAK ditagih (catat sebagai segmen jeda). Bila tidak -> EndSession dengan ended_at = last_seen_at.
4. Login member dari klien: LoginRequest(username, pin) -> verifikasi PIN (hash), cek saldo cukup untuk minimal 1 unit -> StartSession. Batasi 5 percobaan/menit per device.
5. Semua aksi -> audit log; event realtime ke DashboardHub.
6. Test (pakai FakeTimeProvider dari Microsoft.Extensions.TimeProvider.Testing):
   - sesi prepaid habis tepat waktu,
   - perubahan jam di klien tidak memengaruhi tagihan,
   - server mati 2 menit lalu klien kembali -> dilanjutkan, 2 menit tidak ditagih,
   - server mati 10 menit -> sesi ditutup pada last_seen_at,
   - dua operator memulai sesi di PC yang sama bersamaan -> hanya satu berhasil,
   - pindah PC VIP->Reguler menghitung dua segmen dengan tarif berbeda.

Kriteria selesai: semua skenario di atas lulus test otomatis.
```

## PROMPT 12 — Dashboard operator (grid PC realtime)

```text
TAHAP 12: Dashboard operator di src/Web. Rujukan: blueprint 9.

Tugas:
1. Halaman utama "/": grid kartu PC, update realtime via DashboardHub (@microsoft/signalr), state via TanStack Query + Zustand.
   Warna: Tersedia (hijau), Dipakai (biru: nama member/tamu + sisa waktu berjalan), Hampir habis (kuning, < 10 menit),
   Terkunci/Mati (abu), Bermasalah/tamper (merah). Sertakan ikon + label teks (bukan hanya warna, demi aksesibilitas).
2. Filter per grup, pencarian PC/member (Ctrl+K command palette), toggle tampilan kartu/tabel, mode layar sentuh (target tap besar).
3. Klik kartu -> panel samping (shadcn Sheet): info sesi, tombol Mulai sesi (prepaid/postpaid), Tambah waktu, Pindah PC, Akhiri sesi,
   Kirim pesan, Kunci/Buka, Restart, Matikan. Aksi destruktif pakai dialog konfirmasi.
4. Pintasan keyboard: angka PC + Enter untuk membuka panel, T = tambah waktu, M = pesan, L = kunci. Tampilkan bantuan dengan "?".
5. Topbar: shift aktif (placeholder sampai Tahap 17), kas, notifikasi, indikator koneksi realtime.
6. Tema gelap/terang, token warna di Tailwind config, semua teks via i18n.
7. Optimistic UI dibatasi: status akhir selalu mengikuti event server.
8. Test komponen untuk kartu PC (semua status) dan panel aksi.

Kriteria selesai: membuka 2 tab browser, aksi di satu tab tampil di tab lain < 1 detik; dashboard termuat < 2 detik dengan 100 PC dummy.
```

## PROMPT 13 — Kasir sederhana (POS & stok)

```text
TAHAP 13: Modul POS&Inventory versi MVP.

Tugas:
1. CRUD produk & kategori (nama, harga Money, stok, aktif). Penyesuaian stok tercatat (stock_movements: product_id, qty_delta, reason, ref, operator, created_at).
2. Layar kasir: grid produk dengan pencarian & kategori, keranjang, total, metode bayar (Tunai, nanti QRIS/Wallet), input uang diterima + kembalian.
   Bisa menggabungkan tagihan sesi postpaid PC tertentu ke transaksi yang sama.
3. Transaksi atomik (satu DB transaction): buat sales + sale_items (harga disalin saat transaksi), kurangi stok (concurrency token), catat shift_id & operator_id.
   Stok tidak cukup -> tolak (atau izinkan negatif berdasarkan setting, default tolak).
4. Void transaksi: butuh peran Admin+ ATAU PIN supervisor, wajib alasan, membuat transaksi pembalik (bukan menghapus), audit log.
5. Cetak struk: komponen struk HTML untuk printer thermal 58/80 mm (window.print dengan CSS @page), tanpa driver khusus.
6. Test: total & kembalian benar, stok berkurang, void mengembalikan stok, konkurensi stok.

Kriteria selesai: transaksi barang + tagihan PC berhasil dan muncul di riwayat.
```

## PROMPT 14 — Installer server & klien + wizard setup

```text
TAHAP 14: Installer dan wizard pertama kali. Rujukan: blueprint 10.

Server (installer/Server):
1. WiX MSI: pasang Server.Api (publish self-contained win-x64) ke Program Files\<Produk>\Server, data ke %ProgramData%\<Produk>,
   daftarkan Windows Service (auto start, recovery: restart 3x), buka port firewall (5443, 5080), shortcut "Buka Dashboard".
2. Saat start pertama: buat CA internal + sertifikat server (SAN: hostname, semua IP LAN) bila belum ada, simpan di LocalMachine store.
3. Wizard /setup (React, hanya aktif bila belum ada owner): nama warnet & logo, akun owner (+2FA), tarif awal (pakai seed, bisa diubah),
   pilihan database (SQLite default / PostgreSQL + tes koneksi), cek port, jadwal backup, buat token pairing pertama. Tampilkan progress langkah.

Klien (installer/Client):
4. WiX MSI dengan properti publik SERVER dan TOKEN: `ClientSetup.msi /qn SERVER=192.168.1.2 TOKEN=XXXXXX`.
   Pasang Client.Service (service LocalSystem, auto start, recovery restart), Client.Shell, Client.Updater, WebView2 Evergreen bootstrapper bila belum ada.
   ACL folder instalasi: hanya SYSTEM & Administrators yang bisa menulis.
   Tulis SERVER/TOKEN ke client.json; jangan simpan TOKEN setelah pairing berhasil.
5. Opsional (custom action/skrip PowerShell terpisah): buat akun Windows standar "kiosk" bila belum ada.
6. Uninstall bersih (service dihapus, registry dikembalikan).
7. CI: tambahkan job build kedua MSI sebagai artifact.
8. docs/panduan-operator/instalasi.md (bahasa Indonesia, langkah bergambar placeholder).

Kriteria selesai: di VM Windows bersih, pasang Server.msi -> wizard -> pasang Client.msi senyap di VM kedua -> PC muncul di dashboard,
total < 15 menit. Ini juga kriteria akhir FASE 1 (MVP): siap dipilot di satu warnet.
```

---

# FASE 2 — OPERASIONAL

## PROMPT 15 — Member & Wallet berbasis ledger

```text
TAHAP 15: Modul Members&Wallet. Rujukan: blueprint 2, 7 (aturan emas).

Tugas:
1. CRUD member: username unik, nama, telepon, level, PIN (4–6 digit, di-hash), aktif/nonaktif, reset PIN oleh operator (audit).
2. WalletService (ganti implementasi sementara dari Tahap 11):
   - GetBalance(walletId) = SUM(ledger_entries.amount). Boleh cache/snapshot terhitung tapi sumber kebenaran tetap SUM.
   - TopUp(memberId, amount, paymentMethod, operatorId, shiftId) -> entri TopUp (+), plus entri Bonus bila aturan TopUpBonus cocok.
   - Charge(walletId, amount, refType, refId) -> entri negatif; tolak bila saldo tidak cukup (kecuali kebijakan izinkan minus = false default).
   - Reverse(entryId, reason, operatorId) -> entri Reversal dengan nilai berlawanan, ref ke entri asli; tidak bisa membalik dua kali.
   - Semua operasi dalam transaksi DB dengan isolasi yang mencegah double-spend (SERIALIZABLE di Postgres; di SQLite BEGIN IMMEDIATE).
3. Sesi member: potong saldo secara bertahap (tiap unit tagihan) ATAU di akhir sesi dengan reservasi — pilih "potong per unit" agar saldo
   di dashboard akurat dan tidak minus saat listrik mati; catat keputusan di ADR.
4. Web: halaman Member (tabel, detail dengan riwayat ledger, tombol Top-up dengan nominal cepat 10k/20k/50k/100k), mutasi saldo bisa diekspor CSV.
5. Test: saldo selalu = SUM, top-up + bonus, reversal, double-spend konkuren (20 task paralel) tidak menghasilkan saldo negatif.

Kriteria selesai: member login di klien, saldo berkurang per unit, terlihat realtime di overlay & dashboard.
```

## PROMPT 16 — Paket, kupon, level member, editor tarif

```text
TAHAP 16: Fitur tarif lanjutan di UI + integrasi ke mesin tarif (logika sudah ada dari Tahap 03).

Tugas:
1. Editor profil tarif di dashboard (CanManage): tarif per kelas PC, pita waktu (visual mingguan 7×24), satuan tagihan, tarif minimum.
   Simpan sebagai pricing_rules (params_json tervalidasi skema). Setiap perubahan -> audit log dengan diff lama/baru.
2. Simulator tarif di editor: pilih kelas PC, member level, jam mulai & durasi -> tampilkan Quote dengan rincian (pakai endpoint yang memanggil IPricingEngine).
3. Paket: CRUD (durasi, harga, jam berlaku, masa aktif setelah dibeli, kelas PC). Beli paket dari kasir atau saldo member -> member_packages(member_id, package_id, remaining_minutes, expires_at).
4. Kupon: CRUD (kode, persen/nominal, kuota, berlaku sampai, syarat). Pemakaian tercatat (coupon_redemptions) dan atomik terhadap kuota.
5. Level member: CRUD dengan persen diskon; naik level otomatis berdasarkan total top-up (opsional, setting).
6. Versi tarif: sesi yang sedang berjalan memakai versi profil saat sesi dimulai (snapshot id/versi), bukan tarif yang baru diubah.
7. Test: kuota kupon tidak terlampaui saat konkuren, perubahan tarif tidak memengaruhi sesi berjalan, paket terpakai benar.
```

## PROMPT 17 — Shift & kas

```text
TAHAP 17: Modul Shifts&Cash. Kriteria fase: "Tutup shift cocok dengan kas fisik".

Tugas:
1. Buka shift: operator memasukkan kas awal. Satu operator hanya punya satu shift terbuka. Transaksi uang (top-up tunai, penjualan, tagihan postpaid)
   WAJIB terikat ke shift terbuka; tanpa shift -> diblokir dengan pesan jelas.
2. Kas masuk/keluar manual (mis. beli galon) dengan alasan -> cash_movements, audit.
3. Tutup shift: hitung expected_cash = kas awal + semua penerimaan tunai − pengeluaran tunai − refund tunai; operator input closing_cash
   (opsional dengan kalkulator pecahan uang); tampilkan selisih; selisih > ambang memerlukan catatan.
4. Laporan shift (cetak & PDF): ringkasan per metode bayar, per kategori (billing PC, F&B, top-up), void, selisih.
5. Serah terima: shift berikutnya bisa melihat ringkasan shift sebelumnya.
6. Shift tetap tercatat bila server mati (tidak ada data in-memory).
7. Test: expected_cash benar pada skenario campuran (tunai, QRIS dummy, wallet, void, refund), tidak bisa transaksi tanpa shift.
```

## PROMPT 18 — Audit log & peran granular

```text
TAHAP 18: Modul Audit dan penguatan peran. Rujukan: blueprint 1 (prinsip 4), 8.

Tugas:
1. IAuditLogger.Log(actor, action, target, detail) dipanggil dari semua modul (pastikan sudah ada di: tarif, void, top-up, reversal, remote,
   pengaturan, user, pairing, buka laci kas, shutdown massal). Buat test arsitektur (NetArchTest atau refleksi) / checklist yang memastikan
   endpoint yang diberi atribut [SensitiveAction] selalu menulis audit.
2. Audit append-only + hash berantai (kolom prev_hash, hash = SHA256(prev_hash + isi)) agar penghapusan/manipulasi terdeteksi; endpoint verifikasi rantai.
3. Halaman Audit (CanManage): filter aktor, aksi, tanggal, target; ekspor CSV.
4. Matriks izin granular di atas peran (mis. operator boleh void ≤ Rp20.000 tanpa supervisor) disimpan di settings, diedit oleh Owner.
5. Deteksi anomali dasar: notifikasi ke owner bila void per shift > N, banyak login gagal, atau perubahan tarif di luar jam kerja.
6. Test: rantai hash rusak terdeteksi, aksi sensitif tanpa izin -> 403 dan tetap tercatat sebagai percobaan.
```

## PROMPT 19 — Laporan dasar

```text
TAHAP 19: Modul Reports (dasar).

Tugas:
1. Laporan: pendapatan per hari/minggu/bulan (dipecah: billing PC, F&B, top-up, paket), per shift, per operator, per grup PC,
   pemakaian per PC (jam terpakai & okupansi %), produk terlaris, member top-up terbesar.
2. Semua laporan dihitung dari ledger, sales, sessions — bukan angka tersimpan terpisah. Gunakan query agregat efisien + index;
   untuk rentang besar sediakan tabel ringkasan harian yang dibangun ulang dari data mentah (bisa direbuild kapan pun).
3. Zona waktu laporan = WIB; batas hari mengikuti setting "jam tutup buku" (mis. 06:00) karena warnet buka lewat tengah malam.
4. Web: halaman Laporan dengan pemilih rentang tanggal, grafik (Recharts), tabel, ekspor CSV & PDF.
5. Test: angka laporan = jumlah data mentah pada dataset seed; batas hari jam tutup buku benar.

Kriteria akhir FASE 2: satu minggu pilot tanpa selisih kas.
```

---

# FASE 3 — KEAMANAN & SKALA

## PROMPT 20 — Penguncian PC berlapis (anti-tamper)

```text
TAHAP 20: Implementasi lapisan penguncian di klien. Rujukan: blueprint 4.3 (WAJIB baca seluruhnya).
Batasan etis: hanya untuk PC milik warnet dengan akun kiosk yang disediakan; jangan gunakan teknik yang menyerupai malware
(tidak menyembunyikan proses, tidak injeksi ke proses lain, tidak mematikan antivirus).

Tugas:
1. Akun kiosk non-admin (sudah dibuat di installer). Tool admin di Client.Service untuk memverifikasi akun tsb bukan anggota Administrators.
2. Shell kustom: set HKU\<SID kiosk>\Software\Microsoft\Windows NT\CurrentVersion\Winlogon\Shell = path Client.Shell.exe.
   Deteksi edisi Windows; bila Enterprise/Education tersedia, dokumentasikan opsi Shell Launcher. Fallback: jendela topmost di semua monitor.
   Sediakan "mode teknisi" (Maintenance) yang mengembalikan explorer sementara dengan PIN admin + audit.
3. Low-level keyboard hook (WH_KEYBOARD_LL) di Client.Shell saat Locked: blokir Win, Alt+Tab, Alt+Esc, Ctrl+Esc, Alt+F4. Saat Active, blokir hanya
   kombinasi yang ditentukan policy.
4. Policy registry untuk user kiosk (diterapkan Service, bisa dikembalikan): DisableTaskMgr, DisableRegistryTools, DisableCMD, NoRun, NoControlPanel,
   DisableLockWorkstation, DisableChangePassword, HideFastUserSwitching, opsi blokir USB storage. Semua dikonfigurasi dari policy server.
5. Watchdog: Service memantau Shell (Tahap 9), Shell memantau Service via pipe; bila Service hilang > 30 detik, Shell tetap mengunci layar
   dan meminta restart (sesuai kebijakan). Service recovery = restart.
6. Integritas: saat start, Service memverifikasi tanda tangan Authenticode & hash file Shell/Updater; ACL folder dicek; gagal -> TamperEvent + lock.
7. TamperEvent ke server untuk: Shell dibunuh, hook gagal, file berubah, upaya ganti jam, akun kiosk jadi admin. Dashboard: kartu PC merah + alert.
8. Checklist uji manual di docs/test-lockdown.md (Win10 & Win11): coba Task Manager, Ctrl+Alt+Del, Win+R, kill proses, ganti jam, colok USB, safe mode.

Kriteria selesai: semua item checklist ditahan atau terdeteksi & dilaporkan.
```

## PROMPT 21 — Blokir aplikasi & situs, policy per grup

```text
TAHAP 21: Modul Policies. Rujukan: blueprint 4.4.

Tugas:
1. Policy di server: blocklist & allowlist aplikasi (nama exe, path, hash SHA256, publisher), daftar situs blokir, kombinasi tombol yang diblokir,
   pengaturan registry kiosk, mode (Blocklist/Allowlist). Ditetapkan per device_group. Perubahan -> PolicyUpdate (berversi) ke klien.
2. Klien: pemantau proses via ETW (Microsoft-Windows-Kernel-Process) atau WMI Win32_ProcessStartTrace; cocokkan, hentikan proses terlarang,
   tampilkan notifikasi di Shell, kirim event ke server (ringkas, dibatasi frekuensi).
3. Filter situs: resolver DNS kecil di server (mis. pakai library DNS .NET, port 53, forward ke upstream) dengan blocklist, atau dokumentasikan integrasi
   dengan resolver eksternal. Klien diset memakai DNS server warnet; kebijakan browser (Chrome/Edge/Firefox via registry policy) mematikan DNS-over-HTTPS.
4. UI: editor policy dengan impor daftar, pemilih exe dari daftar proses PC yang sedang berjalan, pratinjau grup yang terdampak.
5. Test: pencocokan aturan (unit), PolicyUpdate versi lebih lama diabaikan klien, DNS mengembalikan NXDOMAIN untuk domain terblokir.
```

## PROMPT 22 — Chat, pesan, lihat layar & remote

```text
TAHAP 22: Komunikasi dan dukungan jarak jauh. Rujukan: blueprint 1 (prinsip 5), 8 (Privasi).

Tugas:
1. Chat dua arah operator <-> PC: tersimpan di DB (chat_messages), notifikasi suara di dashboard, tombol "Panggil operator" di lock screen.
2. Pesan broadcast ke semua PC / per grup.
3. Daftar proses jarak jauh: operator meminta daftar proses (nama, PID, memori) dan dapat mengakhiri proses (audit).
4. Screenshot / lihat layar: atas permintaan operator (peran tertentu), klien mengambil tangkapan layar terkompresi dan mengirimnya.
   Klien WAJIB menampilkan indikator jelas ("Layar sedang dilihat operator") selama berlangsung. Audit log selalu.
5. Remote control: RemoteSessionRequest -> implementasi sederhana berbasis stream screenshot + input event, ATAU integrasi dengan tool remote
   yang sudah ada; indikator wajib + bisa menolak sesuai kebijakan warnet. Bila terlalu besar, kerjakan screenshot dulu dan catat sisanya di PROGRESS.
6. Test: indikator selalu dikirim sebelum capture dimulai, audit tercatat, izin peran ditegakkan.
```

## PROMPT 23 — Auto-update bertahap

```text
TAHAP 23: Modul Updates + Client.Updater. Rujukan: blueprint 10 (Update).

Tugas:
1. Format paket: zip berisi file + manifest.json (versi, channel, daftar file + SHA256, minimal versi sebelumnya), ditandatangani
   (Ed25519 atau RSA; kunci publik ditanam di klien). Tool CLI di /tools/PackageSigner untuk membuat & menandatangani paket.
2. Server: unggah paket (Owner), channel stable/beta, rollout bertahap (persentase PC, deterministik berdasarkan hash deviceId),
   jadwal jendela update (mis. 03:00–07:00 atau saat PC idle tanpa sesi), status per device.
3. Klien: terima UpdateAvailable -> Service memanggil Updater: unduh (resume), verifikasi tanda tangan & hash, tunggu PC idle, hentikan Shell,
   ganti file (folder versi berdampingan: \versions\1.2.3\ lalu switch pointer), jalankan ulang, laporkan versi baru.
   Gagal start / tidak check-in dalam 5 menit -> rollback otomatis ke versi sebelumnya.
   Catatan protokol (protokol v2): tambahkan kolom hash SHA-256 dan tanda tangan paket pada pesan `UpdateAvailable` di `Shared` (dan naikkan `ProtocolVersion` ke 2) sebelum menerapkan unduhan update.
4. Health gate: bila > X% PC di gelombang pertama gagal, rollout dihentikan otomatis dan owner diberi alert.
5. Update server: installer MSI baru menjalankan migrasi DB dengan backup sebelumnya; rollback = restore backup + versi lama.
6. Test: tanda tangan palsu ditolak, hash berbeda ditolak, rollback saat versi baru crash (simulasi), persentase rollout konsisten.
```

## PROMPT 24 — Instalasi massal & penemuan server otomatis

```text
TAHAP 24: Deploy massal. Rujukan: blueprint 10 (Klien, tiga jalur massal).

Tugas:
1. Penemuan server: server mengumumkan diri via mDNS (_billing._tcp) dan menjawab UDP broadcast discovery; installer klien tanpa SERVER
   akan mencari otomatis dan menampilkan pilihan bila ada lebih dari satu.
2. Image cloning: deteksi kloning (fingerprint MachineGuid/MAC berubah) -> hapus identitas lama, pairing ulang otomatis memakai token multi-pakai.
   Sediakan perintah `Client.Service.exe --prepare-image` yang membersihkan identitas sebelum sysprep/capture.
3. Skrip PowerShell /tools/Deploy-Clients.ps1: daftar IP/hostname -> salin MSI via SMB admin share, jalankan msiexec /qn dengan kredensial admin
   yang diminta saat runtime (tidak disimpan), laporan hasil per PC.
4. Push dari dashboard untuk PC terdaftar = memakai mekanisme update Tahap 23.
5. Docs: panduan instalasi massal bahasa Indonesia.
```

## PROMPT 25 — Simulator klien & chaos test

```text
TAHAP 25: tools/ClientSimulator dan uji ketahanan. Rujukan: blueprint 11.

Tugas:
1. ClientSimulator: CLI yang menjalankan N klien palsu (100–500) memakai protokol nyata (pairing dengan token multi-pakai, Hello, Heartbeat,
   ack perintah, login member acak), dengan opsi --disconnect-rate, --latency, --clock-skew.
2. Uji beban: 300 klien tersambung, ukur latensi perintah (p50/p95/p99), CPU & memori server, waktu muat dashboard. Hasil disimpan di docs/perf/.
   Target: perintah < 500 ms (p95), dashboard < 2 detik.
3. Chaos test otomatis (bisa di proyek tests/Chaos dengan tag terpisah):
   matikan server di tengah sesi lalu nyalakan (dalam & luar recovery window), putus jaringan klien, ubah jam klien ±2 jam,
   bunuh proses klien, kirim perintah duplikat. Setelah tiap skenario, verifikasi: total tagihan sesuai rumus, saldo = SUM ledger, tidak ada sesi ganda.
4. Perbaiki bottleneck yang ditemukan (mis. batching update last_seen_at, cache ConnectionRegistry) dan dokumentasikan.

Kriteria akhir FASE 3: chaos test lulus, 100 PC simulasi stabil 24 jam.
```

---

# FASE 4 — PEMBEDA

## PROMPT 26 — Relay cloud & top-up QRIS

```text
TAHAP 26: Komponen cloud kecil + QRIS. Rujukan: blueprint 3 (cloud opsional), 13 (Catatan QRIS).

Arsitektur: Cloud.Relay (ASP.NET Core minimal API, bisa di-deploy ke VPS/Container) menerima webhook payment gateway dari internet.
Server lokal membuka koneksi KELUAR ke Cloud.Relay (SignalR client atau long-polling HTTPS) untuk mengambil event — tanpa port-forward.

Tugas:
1. Proyek baru src/Cloud.Relay + tests. Autentikasi server lokal ke relay pakai kunci instalasi (dari lisensi/registrasi), TLS publik.
2. Abstraksi IPaymentGateway (buat QRIS dinamis, verifikasi webhook, cek status) dengan satu implementasi gateway Indonesia
   (mis. Midtrans/Xendit; pilih satu, buat adapter terpisah agar mudah ganti) + implementasi Fake untuk dev.
3. Alur: member/kasir memilih top-up QRIS -> server lokal minta QR ke gateway (lewat relay atau langsung bila ada internet) -> tampilkan QR di
   lock screen/kasir -> gateway mengirim webhook ke relay -> relay verifikasi tanda tangan, simpan, teruskan ke server lokal -> server lokal
   memverifikasi ulang status ke gateway -> TopUp ke ledger (idempoten berdasarkan order_id) -> notifikasi ke klien.
4. Rekonsiliasi: job berkala mencocokkan transaksi pending dengan status gateway; transaksi kedaluwarsa ditandai.
5. Test: webhook duplikat tidak menambah saldo dua kali, tanda tangan palsu ditolak, relay offline -> event diambil saat kembali.
```

## PROMPT 27 — Portal member

```text
TAHAP 27: Portal member (web, mobile-first), dilayani server lokal (akses di LAN) dan opsional via cloud.

Tugas: login member (username + PIN + rate limit), lihat saldo & riwayat ledger, sisa paket, top-up QRIS, beli paket, ganti PIN,
lihat PC yang kosong. Pisahkan auth member dari auth staf (skema cookie berbeda). i18n, PWA (installable).
Test: member tidak bisa mengakses data member lain (uji IDOR).
```

## PROMPT 28 — Notifikasi & alert Telegram

```text
TAHAP 28: Modul Notifications.

Tugas: abstraksi INotificationChannel (Dashboard, Telegram; mudah ditambah WhatsApp nanti). Bot Telegram (token disimpan DPAPI),
owner mendaftarkan chat lewat kode verifikasi. Event: tutup shift (ringkasan), selisih kas, tamper, PC offline massal, void berlebih,
pendapatan harian, update gagal. Aturan per event (aktif/nonaktif, jam tenang). Antrean keluar dengan retry bila internet putus.
Test: aturan jam tenang, retry, tidak ada data sensitif di pesan.
```

## PROMPT 29 — Launcher game & aplikasi

```text
TAHAP 29: Launcher di Client.Shell. Rujukan: blueprint 4.6.

Tugas: katalog game/aplikasi di server (nama, ikon, path exe per grup PC, argumen, kategori, urutan, tag "populer"), dikirim lewat PolicyUpdate.
Shell menampilkan grid launcher bergaya modern (pencarian, kategori, cover art), meluncurkan aplikasi sebagai user kiosk.
Klien melaporkan app yang tidak ditemukan di PC (path salah) ke dashboard. Statistik pemakaian per game (durasi proses berjalan) untuk laporan.
Integrasi dengan allowlist: item launcher otomatis masuk allowlist grupnya.
```

## PROMPT 30 — Dashboard owner

```text
TAHAP 30: Dashboard owner (OwnerOnly), responsif untuk HP. Rujukan: blueprint 9.

Konten: kartu KPI (pendapatan hari ini vs kemarin vs rata-rata 7 hari), grafik pendapatan harian/mingguan, heatmap jam ramai (hari × jam),
PC terlaris & PC jarang dipakai, perbandingan antar shift/operator, tren member baru & aktif, daftar anomali (void, selisih kas, tamper).
Semua dari endpoint Reports (Tahap 19), tambahkan agregat baru bila perlu dengan test. Akses dari HP di luar LAN = via cloud (Tahap 32);
di tahap ini cukup di LAN.
```

## PROMPT 31 — Wake-on-LAN, print billing, telemetri perangkat

```text
TAHAP 31: Fitur operasional tambahan. Rujukan: blueprint 4.6.

Tugas:
1. Wake-on-LAN: server mengirim magic packet UDP broadcast ke MAC device (per PC, per grup, "nyalakan semua" terjadwal).
2. Print billing: klien membaca event Microsoft-Windows-PrintService/Operational (ID 307) -> PrintEvent(halaman, printer, dokumen);
   server menagih berdasarkan tarif per halaman (hitam/warna per printer) ke sesi/member atau tagihan kasir.
3. Telemetri: LibreHardwareMonitorLib di Service -> CPU/GPU suhu & beban, RAM, disk sisa & SMART dasar, tiap 60 detik;
   alert bila suhu > ambang atau disk < 10%. Tampil di panel PC dashboard dengan grafik kecil.
4. Paket diagnosis satu klik (klien & server): zip log + konfigurasi tanpa rahasia/PIN, untuk teknisi.

Kriteria akhir FASE 4: top-up QRIS otomatis berjalan di warnet pilot.
```

---

# FASE 5 — BISNIS

## PROMPT 32 — Sinkron cloud & multi-cabang

```text
TAHAP 32: Cloud multi-cabang (memperluas Cloud.Relay menjadi Cloud.Api atau proyek terpisah).

Tugas:
1. Model: Organization -> Branch (satu server lokal per cabang). Server lokal mendaftar ke cloud dengan kode aktivasi.
2. Sinkron satu arah lokal -> cloud (outbox pattern): ledger_entries, sales, sessions, shifts, audit (data ringkas, tanpa PIN/password)
   dikirim batch dengan id global (UUIDv7) & idempoten; tahan internet putus berhari-hari.
3. Cloud memakai PostgreSQL; dashboard owner cloud menampilkan laporan gabungan & per cabang, akses dari HP di mana saja (auth + 2FA).
4. Opsional dua arah terbatas: member & saldo lintas cabang — tandai sebagai keputusan desain besar; tanyakan saya dulu sebelum mengimplementasikan.
5. Test: sinkron ulang tidak menggandakan data, urutan acak tetap konsisten, cabang offline lalu online menyusul.

Kriteria selesai: dua cabang terlihat dalam satu laporan.
```

## PROMPT 33 — Lisensi

```text
TAHAP 33: Modul Licensing.

Tugas: file lisensi bertanda tangan (Ed25519) berisi id pelanggan, jumlah PC maksimum, fitur (modul pembeda, cloud, multi-cabang), masa berlaku.
Validasi offline di server lokal; refresh berkala via cloud bila ada internet. Masa tenggang 14 hari bila tidak bisa refresh.
Saat lisensi habis: JANGAN mematikan billing yang berjalan (warnet tetap bisa beroperasi dasar), batasi fitur premium & tampilkan peringatan.
Tool internal penerbit lisensi di /tools/LicenseIssuer (tidak ikut dirilis). Test: tanda tangan palsu, batas PC, masa tenggang.
```

## PROMPT 34 — Backup lokal & cloud

```text
TAHAP 34: Backup.

Tugas: backup terjadwal (SQLite: online backup API / VACUUM INTO; PostgreSQL: pg_dump), terenkripsi AES-GCM dengan kunci dari DPAPI + kunci
pemulihan yang ditunjukkan sekali ke owner, rotasi (7 harian, 4 mingguan, 12 bulanan), salinan ke folder jaringan/USB dan ke cloud (opsional).
Fitur restore dari dashboard/wizard dengan pratinjau tanggal. Uji restore otomatis mingguan ke DB sementara + laporan hasil ke owner.
Test: backup -> restore -> SUM ledger identik.
```

---

# RILIS

## PROMPT 35 — Hardening & checklist rilis

```text
TAHAP 35: Persiapan rilis 1.0. Jangan menambah fitur baru.

Tugas:
1. Audit keamanan mandiri: OWASP ASVS level 1 untuk dashboard/portal (IDOR, CSRF, XSS, rate limit, header keamanan), review semua endpoint
   memiliki authorization, rahasia tidak ada di log/repo (jalankan secret scan), dependensi tanpa CVE kritis (dotnet list package --vulnerable, npm audit).
2. Code signing semua binary & MSI di CI (sertifikat dari secret CI). Siapkan langkah kirim sampel ke vendor antivirus (docs/release/antivirus.md).
3. Telemetri crash anonim dengan opsi menolak (default: tanya saat setup).
4. Dokumentasi: panduan operator (bahasa Indonesia, dengan screenshot), panduan owner, panduan teknisi (instalasi, troubleshooting, paket diagnosis),
   CHANGELOG otomatis dari Conventional Commits, kebijakan privasi template untuk warnet.
5. Lab VM: jalankan ulang checklist lockdown (Tahap 20), instalasi bersih, upgrade dari versi beta, rollback.
6. Rilis ke channel beta -> pilot 1–2 warnet -> stable.
7. Buat docs/release/checklist.md yang bisa dicentang untuk setiap rilis berikutnya.
```

---

# Prompt pendukung (pakai kapan saja)

### Prompt Perbaikan Bug

```text
Ada bug: [jelaskan gejala, langkah reproduksi, log/error].
Perilaku yang diharapkan: [...].
Langkah:
1. Temukan akar masalah dulu; tunjukkan file & baris penyebab dan alasannya. Jangan langsung mengubah kode.
2. Tulis test yang GAGAL karena bug ini.
3. Perbaiki di lapisan paling sempit yang bertanggung jawab. Jangan refactor hal lain.
4. Pastikan test baru dan semua test lama hijau.
5. Bila bug menyentuh uang/waktu, periksa apakah ada data yang sudah salah tercatat dan usulkan skrip koreksi berbasis entri pembalik (bukan UPDATE).
```

### Prompt Review Tahap

```text
Review hasil Tahap [nomor] terhadap docs/blueprint.md dan kriteria selesai tahap tsb.
Periksa khusus:
- Pelanggaran prinsip (uang float, UPDATE saldo, DateTime.Now, klien menghitung tagihan, aksi sensitif tanpa audit).
- Kondisi balapan & idempotensi.
- Perilaku saat server mati / jaringan putus.
- Batas modul dilanggar (akses tabel modul lain).
- Teks UI tanpa i18n, test yang hilang.
Keluarkan daftar temuan: [Kritis/Sedang/Minor] file:baris — masalah — saran perbaikan. Jangan mengubah kode sebelum saya setujui.
```

### Prompt Melanjutkan Sesi

```text
Lanjutkan pekerjaan. Baca docs/PROGRESS.md dan git log 20 commit terakhir, ringkas posisi kita saat ini,
sebutkan tahap berikutnya beserta sisa TODO dari tahap sebelumnya, lalu tunggu konfirmasi saya.
```

### Prompt Saat AI Mulai Melenceng

```text
Berhenti. Kamu keluar dari cakupan Tahap [nomor] / melanggar aturan di Konteks Induk: [sebutkan].
Kembalikan perubahan yang tidak diminta, lalu kerjakan hanya poin [x] sesuai prompt tahap. Jelaskan rencanamu dalam ≤5 poin sebelum menulis kode.
```
