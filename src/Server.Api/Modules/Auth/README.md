# Modul Auth & Roles

Mengelola autentikasi staf (`Operator`, `Admin`, `Owner`) dengan cookie `HttpOnly` + `Secure` + `SameSite=Strict`, proteksi Antiforgery (`X-XSRF-TOKEN`), hash password PBKDF2 (`PasswordHasher<User>`), lockout 5x gagal selama 15 menit berbasis `TimeProvider`, rate limiter per IP pada login, 2FA TOTP RFC 6238 (wajib untuk Owner, secret terenkripsi `IDataProtector`/DPAPI), setup Owner pertama sekali pakai, CRUD pengguna `/api/users` dengan kebijakan `CanOperate`/`CanManage`/`OwnerOnly`, serta jejak audit append-only untuk seluruh aksi sensitif.
