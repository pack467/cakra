# Blueprint Teknis: Software Billing Warnet Modern

*Arsitektur, workflow, dan roadmap pengembangan · v1.0 · Desember 2026*

## 1. Ringkasan dan keputusan kunci

Dokumen ini adalah rencana lengkap untuk membangun software manajemen warnet dan game center yang setara dengan Cyberindo Billing pada fitur inti, lalu melampauinya pada kemudahan pakai, tampilan, keamanan, kemudahan update, dan analitik. Target pengguna: warnet kecil (5–15 PC, satu operator) sampai besar (100+ PC, beberapa shift, beberapa cabang).

| Keputusan | Pilihan | Alasan singkat |
| --- | --- | --- |
| OS klien | Windows 10/11 64-bit | Menghindari beban kompatibilitas OS lama |
| Bahasa | C# di .NET LTS terbaru | Satu bahasa untuk klien, server, dan updater; akses Windows lengkap |
| Server | ASP.NET Core, modular monolith, berjalan sebagai Windows Service | Mudah dipasang dan dirawat, cukup untuk ratusan PC |
| Realtime | SignalR (WebSocket) | Reconnect otomatis dan pola perintah dua arah siap pakai |
| Database | SQLite (WAL) untuk satu lokasi, PostgreSQL untuk skala besar dan cloud, lewat EF Core | Nol instalasi untuk warnet kecil, jalur upgrade jelas |
| UI | React + TypeScript + Tailwind + shadcn/ui | Hasil visual terbaik dan komponen siap pakai |
| Shell klien | WPF + WebView2 | Lock screen memakai UI web yang sama, tema mudah diganti |
| Installer | WiX (MSI) | Silent install, cocok untuk skrip massal atau GPO |
| Model | Server lokal di LAN + cloud opsional | Tetap jalan tanpa internet |

Prinsip yang tidak boleh dilanggar:

1. Server adalah sumber kebenaran untuk waktu, saldo, dan tarif. Klien hanya menampilkan dan menjalankan perintah.
2. Uang dicatat sebagai ledger (buku besar) yang hanya bisa ditambah, tidak diubah.
3. Listrik mati dan jaringan putus adalah kejadian normal, bukan error.
4. Semua aksi sensitif tercatat di log audit.
5. Fitur yang menyangkut privasi pengguna (lihat layar, kontrol jarak jauh) harus transparan bagi pengguna.

## 2. Persona dan kebutuhan

- **Operator/kasir:** cepat, minim klik, tidak boleh salah hitung. Butuh melihat semua PC sekilas, menambah waktu, menjual barang, menutup shift.
- **Owner:** laporan pendapatan, kontrol karyawan, pantau dari HP, deteksi kecurangan.
- **Member/pengguna:** login mudah, lihat sisa waktu dan saldo, top-up tanpa antri.
- **Teknisi:** instalasi cepat, diagnosis jelas, update tanpa mendatangi tiap PC.
- **Kamu sebagai pemilik produk:** lisensi, dukungan jarak jauh, laporan crash.

Di luar cakupan awal: dukungan Windows 7/8, klien Linux/macOS, diskless boot (Fase 6), aplikasi akuntansi lengkap.

## 3. Arsitektur sistem

```
                  (opsional) CLOUD
     Lisensi - Multi-cabang - Webhook QRIS - Notifikasi
                        ^
                        | koneksi keluar (HTTPS)
  +---------------------+------------------------+
  |              SERVER LOKAL (LAN)              |
  |  ASP.NET Core - SignalR - DB - Web Dashboard |
  +-------^----------------^----------------^----+
          | WebSocket+TLS  | HTTPS          | HTTPS
    +-----+-----+     +----+-----+     +----+-----+
    | PC Klien  | ... | Operator |     | Owner/HP |
    | Service + |     | (browser)|     | (browser)|
    | Shell     |     +----------+     +----------+
    +-----------+
```

Klien terhubung ke server lewat WebSocket yang selalu terbuka (heartbeat tiap 5–10 detik). Operator dan owner memakai dashboard web yang dilayani server yang sama. Cloud hanya dipakai untuk hal yang butuh internet, dan server lokal yang membuka koneksi keluar sehingga tidak perlu port-forward.

Topologi:

- **Kecil:** satu PC kasir menjalankan server dan dashboard sekaligus, dengan SQLite.
- **Menengah:** PC server khusus, SQLite atau PostgreSQL, dua sampai tiga operator.
- **Besar/multi-cabang:** PostgreSQL, backup terjadwal, sinkron ke cloud untuk laporan gabungan.

## 4. Klien Windows secara detail

### 4.1 Tiga proses

| Proses | Hak akses | Tugas |
| --- | --- | --- |
| Client.Service | SYSTEM, auto-start, recovery otomatis | Koneksi ke server, state sesi, eksekusi perintah (lock, shutdown, restart), penegakan policy, watchdog |
| Client.Shell | Sesi user (non-admin) | Lock screen, timer, chat, launcher game, notifikasi |
| Client.Updater | SYSTEM, dipanggil service | Unduh, verifikasi, dan terapkan update; rollback |

Service dan Shell berkomunikasi lewat named pipe dengan ACL yang hanya mengizinkan SYSTEM dan user kiosk. Service meluncurkan Shell di sesi user aktif dan menyalakannya lagi bila mati.

### 4.2 State machine sesi klien

`Booting → Locked → Authenticating → Active → (Paused | Expiring) → Closing → Locked`

Ditambah `Offline` (server tak terjangkau) dan `Maintenance` (mode teknisi, ditandai di dashboard).

### 4.3 Mengunci PC

Ini bagian paling rumit, jadi dibuat berlapis:

1. **Akun Windows standar (non-admin)** khusus pelanggan. Ini fondasi; tanpa ini lapisan lain mudah ditembus.
2. **Shell kustom:** aplikasi Shell diset sebagai pengganti explorer untuk akun kiosk (nilai registry Winlogon Shell per user), sehingga tidak ada desktop yang bisa diakses saat terkunci. Beberapa edisi Windows punya Shell Launcher atau Assigned Access; periksa kecocokannya dengan edisi yang dipakai target pasar kamu. Fallback: jendela layar penuh topmost di semua monitor.
3. **Hook keyboard tingkat rendah (WH\_KEYBOARD\_LL)** untuk memblokir tombol Win, Alt+Tab, Alt+Esc, dan sejenisnya. Ctrl+Alt+Del tidak bisa dicegat aplikasi mana pun, jadi tutup lewat policy Windows: nonaktifkan Task Manager, ganti password, dan opsi lain di layar itu.
4. **Policy pembatas:** nonaktifkan Registry Editor, Command Prompt, Run, Control Panel, dan penyimpanan USB bila diinginkan.
5. **Watchdog:** service dikonfigurasi restart otomatis saat gagal. Service dan Shell saling memantau; bila Shell dimatikan paksa, service meluncurkannya lagi dalam hitungan detik, dan bila Service tidak berjalan, PC di-restart sesuai kebijakan.
6. **Integritas:** binary ditandatangani dan hash-nya diperiksa saat start; folder instalasi hanya bisa ditulis oleh SYSTEM.
7. **Event tamper** dikirim ke server, muncul di dashboard, dan bisa memicu alert.

Semua ini hanya untuk PC milik warnet dengan akun yang memang disediakan untuk pelanggan. Jangan dipasang di PC yang bukan milik atau tanpa izin pemiliknya.

### 4.4 Pembatasan aplikasi dan situs

- **Aplikasi:** pantau proses yang dimulai (WMI atau ETW), cocokkan nama dan hash dengan daftar blokir atau daftar izin, lalu hentikan. Mode daftar izin (allowlist) lebih aman untuk game center.
- **Situs:** penyaringan DNS di server (resolver lokal dengan daftar blokir), ditambah kebijakan browser untuk mematikan DNS-over-HTTPS agar tidak mudah dilewati. Lapisan opsional: Windows Filtering Platform.
- Daftar blokir dikelola per grup PC dari dashboard dan didorong ke klien sebagai `PolicyUpdate`.

### 4.5 Saat server tidak terjangkau

Kebijakan per warnet: (a) lanjutkan sesi sampai batas N menit lalu kunci, (b) kunci segera, atau (c) lanjut penuh dan rekonsiliasi nanti. Default yang disarankan: (a) dengan N = 10 menit. Klien menyimpan antrean event dan mengirimnya ulang saat tersambung.

### 4.6 Fitur klien lain

Launcher daftar game dan aplikasi (data dari server), chat dengan operator, peringatan sisa waktu (mis. 10 dan 1 menit), daftar proses untuk diagnosis, telemetri perangkat (CPU, suhu, disk lewat LibreHardwareMonitor), pelacakan print job (event PrintService), dan Wake-on-LAN dari server (paket UDP broadcast).

## 5. Server secara detail

### 5.1 Modul (modular monolith)

Auth & Roles · Devices · Sessions · Pricing · Members & Wallet · POS & Inventory · Shifts & Cash · Reports · Policies (blokir, launcher) · Updates · Notifications · Audit · Licensing.

Tiap modul punya batas jelas (antarmuka dan tabelnya sendiri), jadi bisa dipecah menjadi layanan terpisah kelak tanpa menulis ulang.

### 5.2 Protokol klien–server (SignalR)

- **Klien → Server:** `Hello` (id perangkat, versi, hostname), `Heartbeat`, `LoginRequest`, `LogoutRequest`, `ChatMessage`, `Telemetry`, `TamperEvent`, `PrintEvent`.
- **Server → Klien:** `SessionStart`, `SessionExtended`, `SessionEnd`, `Lock`, `Unlock`, `Message`, `Shutdown`, `Restart`, `PolicyUpdate`, `UpdateAvailable`, `RemoteSessionRequest`.

Setiap perintah punya `commandId` untuk idempotensi (perintah yang terkirim dua kali tidak boleh berefek dua kali) dan menunggu ack dari klien.

### 5.3 Pengaturan waktu yang tahan kecurangan

- Server menyimpan `started_at` (waktu server, UTC). Waktu terpakai selalu dihitung server.
- Klien menampilkan timer dari offset waktu server yang dikirim lewat heartbeat, memakai jam monotonik, bukan jam sistem, sehingga mengubah jam Windows tidak berpengaruh.
- Saat sesi ditutup, biaya dihitung server dari pasangan (start, end).

### 5.4 Pemulihan setelah listrik mati

Setiap heartbeat memperbarui `last_seen_at` pada sesi aktif. Saat server hidup kembali, sesi aktif ditandai `Recovering`. Bila klien tersambung dalam jendela pemulihan (mis. 3 menit), sesi dilanjutkan dan jeda tidak ditagih. Bila tidak, sesi ditutup pada `last_seen_at`, sehingga pelanggan tidak membayar waktu saat listrik mati.

## 6. Mesin tarif

Dibuat sebagai library murni (tanpa UI dan database) supaya bisa dites ratusan kasus.

Komponen aturan:

- Tarif per jam per kelas PC (reguler, VIP, konsol) dan per pita waktu (siang, malam, akhir pekan, happy hour).
- Satuan penagihan dan pembulatan: per menit, per 5 menit, atau per blok; tarif minimum.
- Paket (mis. 3 jam dengan harga tertentu, berlaku jam tertentu, ada kedaluwarsa) dan paket malam.
- Diskon member per level, kupon (kode, kuota, masa berlaku), bonus top-up.
- Prioritas aturan yang jelas dan deterministik.

Antarmuka inti:

```csharp
public interface IPricingEngine
{
    Quote Estimate(PricingContext ctx, DateTimeOffset start, DateTimeOffset end);
    RemainingTime RemainingFor(PricingContext ctx, Money balance, DateTimeOffset now);
}
```

`Money` disimpan sebagai bilangan bulat rupiah. Hindari floating point.

Pengujian: tabel kasus (golden tests) untuk tiap aturan, ditambah property-based test, misalnya biaya tidak pernah turun saat durasi bertambah.

## 7. Skema database (inti)

```
devices(id, name, group_id, mac, ip, token_hash, status, last_seen_at, client_version)
device_groups(id, name, pricing_profile_id, policy_id)
members(id, username, pin_hash, name, phone, level_id, created_at, is_active)
wallets(id, member_id, currency)
ledger_entries(id, wallet_id, amount, kind, ref_type, ref_id, shift_id, operator_id, created_at)
sessions(id, device_id, member_id, plan_id, started_at, ended_at, last_seen_at, status, charged)
pricing_profiles(id, name)
pricing_rules(id, profile_id, kind, params_json, priority)
products(id, name, price, stock, category_id)
sales(id, shift_id, operator_id, total, paid_by, created_at)
sale_items(id, sale_id, product_id, qty, price)
shifts(id, operator_id, opened_at, closed_at, opening_cash, closing_cash, expected_cash)
coupons(id, code, rule_json, quota, expires_at)
policies(id, name, blocklist_json, allowlist_json, launcher_json)
audit_log(id, actor, action, target, detail_json, created_at)
```

Aturan emas: saldo = jumlah `ledger_entries` per dompet. Tidak ada kolom saldo yang diubah langsung. Koreksi dilakukan dengan entri pembalik baru, sehingga semua jejak uang bisa diaudit.

## 8. Keamanan

- **Pairing:** klien baru mendaftar dengan kode atau token sekali pakai dari dashboard, lalu server memberi sertifikat atau token perangkat. PC asing tidak bisa menyambung.
- **Transport:** TLS di semua koneksi, dengan CA internal yang dibuat otomatis saat setup server.
- **Dashboard:** peran (operator, admin, owner), 2FA untuk owner, password di-hash dengan Argon2id (atau PBKDF2 dari ASP.NET Identity), pembatasan percobaan login.
- **Aksi sensitif** (hapus transaksi, ubah tarif, buka laci kas) butuh peran tertentu dan masuk log audit.
- **Rahasia** (kunci API, token) disimpan terenkripsi dengan DPAPI.
- **Backup** otomatis dan terenkripsi, dengan uji restore berkala.
- **Privasi:** lihat layar dan remote kontrol menampilkan indikator di klien dan tercatat di log audit; atur kebijakan dan pemberitahuannya di aturan pemakaian warnet.

## 9. Desain UI/UX

Prinsip: paham dalam 5 detik, bisa dipakai tanpa pelatihan.

**Dashboard operator**

- Grid kartu PC berwarna: Tersedia (hijau), Dipakai (biru, dengan nama dan sisa waktu), Hampir habis (kuning), Terkunci/Mati (abu), Bermasalah/tamper (merah).
- Klik kartu membuka panel samping: tambah waktu, pindah PC, kirim pesan, kunci, restart, lihat proses.
- Pintasan keyboard untuk aksi tersering, pencarian cepat member, mode layar sentuh.
- Bilah atas: shift aktif, kas, notifikasi, status koneksi cloud.

**Dashboard owner:** pendapatan harian dan mingguan, jam ramai (heatmap), PC terlaris, perbandingan antar shift, tren member, notifikasi anomali (mis. banyak void).

**Lock screen klien:** tema per warnet (logo, warna, latar), bahasa Indonesia dan Inggris, tombol login besar, tampilan timer dan saldo.

**Sistem desain:** token warna dan spacing, mode gelap dan terang, kontras sesuai pedoman aksesibilitas, komponen shadcn/ui, ikon konsisten. Semua teks lewat file terjemahan (i18n) sejak awal.

## 10. Instalasi, deploy, dan update

**Server.** Satu installer. Setelah selesai, buka dashboard dan wizard memandu: nama warnet, tarif awal, akun owner, pembuatan sertifikat, cek port, tes database, jadwal backup. Target: dari unduh sampai PC pertama tersambung kurang dari 15 menit.

**Klien.** Instalasi senyap:

```
ClientSetup.msi /qn SERVER=192.168.1.2 TOKEN=XXXXXX
```

Tiga jalur massal: (1) instal di satu PC lalu duplikat image, tiap klien mendaftar ulang saat boot pertama dengan identitas unik; (2) skrip PowerShell dari PC operator; (3) dorong dari dashboard untuk PC yang sudah terdaftar. Server ditemukan otomatis lewat mDNS atau broadcast di LAN, jadi teknisi tidak perlu mengetik IP.

**Update.**

- Server menyimpan manifest versi per saluran: stable dan beta.
- Paket update ditandatangani; klien memverifikasi tanda tangan dan hash sebelum menerapkan.
- Rilis bertahap: 10% PC dulu, lanjut bila sehat; berhenti dan rollback otomatis bila klien gagal check-in.
- Update dijadwalkan di luar jam ramai atau saat PC idle. Update server menjalankan migrasi database otomatis dengan backup sebelumnya.
- Code signing wajib untuk semua binary dan installer. Reputasi SmartScreen dan antivirus butuh waktu, jadi kirim sampel ke vendor antivirus sebelum rilis besar.

## 11. Pengujian dan kualitas

- Unit test untuk mesin tarif dan ledger (cakupan tertinggi).
- Integration test untuk server dengan database nyata.
- Simulator klien: program kecil yang menyalakan 100–500 klien palsu untuk uji beban dan skenario putus-sambung.
- Chaos test: matikan server di tengah sesi, cabut jaringan, ubah jam, matikan proses klien, lalu periksa hasil hitungan.
- Lab VM: Windows 10 dan 11 di Hyper-V untuk uji instalasi, update, dan lock screen.
- Target awal: 300 klien tersambung, perintah sampai ke klien di bawah 500 ms, dashboard termuat di bawah 2 detik.
- Crash reporting dan telemetri anonim (dengan opsi menolak) agar bug di lapangan terlihat.

## 12. Workflow pengembangan

- Git monorepo, trunk-based dengan cabang pendek dan pull request.
- Commit mengikuti Conventional Commits, versi semantik (MAJOR.MINOR.PATCH), changelog otomatis.
- CI (GitHub Actions atau sejenis): build, test, analisis statis, build installer, tanda tangan, unggah ke saluran beta.
- Definition of Done: ada test; ada log audit bila menyentuh uang atau pengaturan; teks UI sudah diterjemahkan; dokumentasi diperbarui.
- Dokumentasi: README per modul, catatan keputusan arsitektur (ADR) singkat, panduan operator berbahasa Indonesia.
- Dukungan: ekspor paket diagnosis (log dan konfigurasi tanpa data sensitif) satu klik untuk teknisi.

## 13. Roadmap detail

Perkiraan kasar untuk satu developer penuh waktu; sesuaikan dengan kemampuan dan waktu kamu.

| Fase | Isi | Kriteria selesai | Perkiraan |
| --- | --- | --- | --- |
| 0. Fondasi | Repo, CI, lab VM, desain UI awal, protokol dasar | Build otomatis menghasilkan installer yang jalan di VM | 2 minggu |
| 1. MVP | Pairing, login, hitung tarif, lock/unlock, monitor realtime, kasir sederhana, installer server dan klien | Satu warnet nyata dipakai seminggu tanpa salah hitung | 8 minggu |
| 2. Operasional | Member, wallet ledger, paket, kupon, shift, peran, laporan dasar, audit | Tutup shift cocok dengan kas fisik | 6 minggu |
| 3. Keamanan dan skala | Anti-tamper, blokir aplikasi dan situs, chat, remote, auto-update bertahap, instalasi massal | Uji chaos lulus, 100 PC simulasi stabil | 6 minggu |
| 4. Pembeda | QRIS, portal member, alert Telegram, launcher game, dashboard owner, Wake-on-LAN, print billing | Top-up QRIS otomatis berjalan di warnet pilot | 6 minggu |
| 5. Bisnis | Cloud, multi-cabang, lisensi, backup cloud | Dua cabang terlihat dalam satu laporan | 8 minggu |
| 6. Lanjutan | Diskless/virtual dan updater game | Riset terpisah, hanya bila ada permintaan jelas | ditentukan nanti |

Total sampai Fase 5 sekitar 8–9 bulan. Jadwalkan uji pilot di satu atau dua warnet nyata sejak akhir Fase 1; masukan lapangan lebih berharga daripada fitur tambahan.

Catatan QRIS: pembayaran lewat payment gateway mengirim webhook dari internet, sedangkan server lokal ada di LAN. Solusinya komponen cloud kecil yang menerima webhook, lalu server lokal mengambilnya lewat koneksi keluar.

## 14. Risiko dan mitigasi

| Risiko | Mitigasi |
| --- | --- |
| Antivirus menandai aplikasi sebagai malware | Code signing, hindari teknik yang menyerupai malware, kirim sampel ke vendor |
| Update Windows merusak fitur kunci layar | Uji tiap rilis Windows di lab, saluran beta, kemampuan rollback |
| Keragaman perangkat keras | Matriks uji, jangan bergantung pada driver spesifik |
| Salah hitung uang | Ledger, golden test, audit, uji pilot |
| Pembobolan oleh pengguna iseng | Pertahanan berlapis, akun non-admin, log tamper, pembaruan rutin |
| Privasi dan hukum (lihat layar, data member) | Indikator, audit, kebijakan privasi, simpan data seperlunya |
| Beban dukungan | Diagnosis satu klik, dokumentasi, update jarak jauh |

## 15. Langkah pertama minggu ini

1. Putuskan nama produk dan buat repo monorepo dengan struktur `Server.Api`, `Server.Core`, `Server.Data`, `Client.Service`, `Client.Shell`, `Client.Updater`, `Shared`, `Web`, `tests`, `installer`, `docs`.
2. Siapkan lab: dua VM Windows 10/11 sebagai klien dan satu server.
3. Buat prototipe tipis: Service klien terhubung ke server lewat SignalR, server menampilkan klien itu di dashboard, tombol Lock/Unlock berfungsi.
4. Tulis mesin tarif beserta golden test sebelum UI kasir.
5. Cari satu warnet yang bersedia jadi pilot dan catat kebutuhan nyatanya.
