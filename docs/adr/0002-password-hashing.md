# ADR 0002 — Pemilihan Algoritma Hash Password (`PasswordHasher<TUser>`)

**Status:** Diterima pada 14 Desember 2026.

## Konteks

Dashboard staf Cakra Billing (`Operator`, `Admin`, `Owner`) memerlukan penyimpanan hash password yang kuat di tabel `users`. Blueprint bagian 8 dan Prompt 06 membuka dua opsi:

1. **Argon2id** melalui paket pihak ketiga seperti `Konscious.Security.Cryptography`.
2. **PBKDF2** melalui `PasswordHasher<TUser>` bawaan ASP.NET Core Identity (`Microsoft.Extensions.Identity.Core` di shared framework `Microsoft.AspNetCore.App`).

## Keputusan

Menggunakan **`PasswordHasher<TUser>` bawaan ASP.NET Core Identity** (versi format V3: PBKDF2 dengan HMAC-SHA512, salt acak 128-bit, subkey 256-bit, 100.000 iterasi).

## Alasan

- **Tanpa paket non-Microsoft:** `PasswordHasher<TUser>` sudah tersedia di shared framework .NET 10 (`Microsoft.AspNetCore.App`), menghindari ketergantungan pada paket pihak ketiga (`Konscious.Security.Cryptography` sudah lama tidak dikelola aktif).
- **Pemeliharaan keamanan jangka panjang:** Microsoft memperbarui parameter iterasi dan format hash melalui pembaruan .NET LTS; `PasswordVerificationResult.SuccessRehashNeeded` memungkinkan upgrade hash otomatis saat pengguna login di masa depan.
- **Pertahanan berlapis:** Hash password dipadukan dengan pembatasan percobaan login (lockout 5x gagal -> 15 menit), rate limiter per IP pada `/api/auth/login`, dan 2FA TOTP wajib untuk Owner.

## Konsekuensi

- Implementasi hash di `Server.Api/Modules/Auth` sangat ringkas dan tidak menambah dependensi NuGet baru.
- Jika di masa depan kebutuhan keamanan menuntut Argon2id, abstraksi `IPasswordHashingService` memungkinkan migrasi bertahap dengan mendeteksi prefix hash lama dan melakukan rehash saat login berhasil.
