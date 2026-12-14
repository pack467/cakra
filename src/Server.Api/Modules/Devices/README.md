# Modul Devices

Mengelola pendaftaran/pairing PC klien (token pairing berkuota/kedaluwarsa dengan hash SHA-256, `POST /api/devices/pair` bebas CSRF namun ber-rate-limit dan mendeteksi kloning image via `machine_fingerprint` + MAC), skema autentikasi `"Device"` (`Authorization: Device <deviceId>:<deviceSecret>` constant-time), CRUD grup PC beserta kelas PC & lookup tarif/policy lintas modul, CRUD & pencabutan (revoke) perangkat + `IDeviceSessionTerminator`, serta hub SignalR & perintah idempoten di Tahap 08. Memiliki tabel `devices`, `device_groups`, `pairing_tokens`, dan `commands`.
