# Billing Warnet Modern

Aplikasi pengelolaan warnet dengan server lokal, klien Windows, dan antarmuka web. Rancangan sistem dan pekerjaan per tahap tercatat di [blueprint](docs/blueprint.md) dan [progres](docs/PROGRESS.md).

## Prasyarat

- Windows 10 atau 11 x64 untuk membangun dan menguji solusi WPF.
- .NET 10 SDK x64. Gunakan `dotnet --list-sdks` untuk memeriksa versi SDK.
- Node.js 24 LTS mulai versi 24.15 dan npm untuk antarmuka web.

## Solusi .NET

Dari root repo, jalankan perintah berikut.

```powershell
dotnet build
dotnet test
```

## Antarmuka web

Dari root repo, jalankan perintah berikut untuk memasang dependensi dan memeriksa build.

```powershell
Set-Location src/Web
npm ci
npm run lint
npm test
npm run build
```

Jalankan `npm run dev` dari `src/Web`. Buka URL lokal yang ditampilkan Vite untuk melihat “Halo” dan ubah pilihan bahasa untuk melihat “Hello”.

## CI

GitHub Actions menjalankan pemeriksaan .NET dan web di runner Windows. Laporan tes tersedia sebagai artefak TRX dan JUnit XML dari pekerjaan yang menjalankan tes. [Workflow CI](.github/workflows/ci.yml)
