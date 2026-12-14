# Modul Members & Wallet

Mengelola akun member, level diskon, dompet, dan buku besar transaksi append-only (`SUM(ledger_entries.amount)` tanpa kolom saldo mutable) termasuk top-up, bonus, dan entri pembalik. Memiliki tabel `members`, `member_levels`, `wallets`, dan `ledger_entries`; diimplementasikan pada Tahap 15.
