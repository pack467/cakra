# ADR 0001 — Stack Billing Warnet Modern

**Status** Diterima pada 14 Desember 2026.

Server lokal di LAN menjalankan operasional warnet tanpa koneksi internet. Cloud bersifat opsional untuk layanan yang memerlukan internet atau koordinasi antar cabang.

- Server dan klien menggunakan C# di .NET 10 LTS. Server terdiri dari modul ASP.NET Core dalam satu proses dan dapat dijalankan sebagai Windows Service. SignalR melalui WebSocket menangani komunikasi realtime.
- EF Core menggunakan SQLite dalam mode WAL secara bawaan. PostgreSQL menjadi pilihan untuk pemasangan yang lebih besar dan layanan cloud.
- Dasbor dan antarmuka layar kunci berbagi React, TypeScript, Vite, Tailwind, dan shadcn/ui. `react-i18next` menangani Bahasa Indonesia dan Bahasa Inggris, dengan Bahasa Indonesia sebagai bawaan.
- Klien menargetkan Windows 10 dan 11 x64. Worker Service menjalankan proses latar belakang. WPF dan WebView2 menampilkan antarmuka. Updater terpisah menerapkan pembaruan, dan WiX menghasilkan installer MSI.
- Tes .NET menggunakan xUnit dan FluentAssertions, dengan FsCheck untuk pengujian berbasis properti dan Testcontainers untuk integrasi PostgreSQL di tahap terkait. Tes web menggunakan Vitest dan Testing Library.

Rujukan arsitektur dan alasan pemilihan stack. [Blueprint bagian 1](../blueprint.md#1-ringkasan-dan-keputusan-kunci)
