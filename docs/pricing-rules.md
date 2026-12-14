# Aturan tarif warnet

Mesin tarif menghitung biaya dari waktu mulai dan selesai sesi. Jam pada aturan tarif mengikuti zona waktu profil, dengan WIB sebagai bawaan. Rincian perhitungan menyimpan waktu dalam UTC dan nilai uang dalam rupiah bulat.

## Urutan perhitungan

1. Pilih tarif per jam untuk kelas PC Reguler, VIP, atau Konsol. Di setiap bagian waktu, tarif yang cocok dengan prioritas tertinggi berlaku. Jika prioritasnya sama, aturan dengan ID terkecil berlaku.
2. Pisahkan waktu yang ditanggung paket. Paket berlaku jika aktivasinya berada dalam jadwal paket dan sebelum waktu kedaluwarsa. Cakupan berakhir pada saat durasi habis atau waktu kedaluwarsa tercapai, mana yang lebih dulu. Harga paket dikenakan satu kali pada sesi yang menggunakan paket. Paket yang sudah dibayar menanggung bagian tersebut tanpa biaya tambahan.
3. Bulatkan total waktu di luar paket ke satuan tagihan, misalnya 1, 5, 15 menit, atau blok khusus. Mode **Ke atas** menagih bagian satuan yang terpakai sebagai satu satuan penuh. Mode **Terdekat** membulatkan ke kelipatan satuan terdekat dan menggenapkan ke atas saat tepat di tengah. Bagian waktu hasil pembulatan mengikuti tarif yang berlaku pada jam tersebut, termasuk ketika ujung waktu tagihan melewati waktu selesai sesi.
4. Jumlahkan biaya semua segmen di luar paket dengan tarif per jam yang berlaku pada masing-masing segmen. Sisa pecahan dijumlahkan dan total biaya per jam dibulatkan ke atas ke rupiah penuh. Tambahkan harga paket sesuai cakupannya.
5. Terapkan diskon member, lalu kupon. Untuk diskon persentase, bulatkan jumlah yang dibayar ke bawah setelah masing-masing diskon. Kupon dinilai pada saat sesi dimulai dan dapat dipakai selama masa berlaku serta kuotanya masih tersedia. Kupon nominal dapat menurunkan tagihan hingga Rp 0.
6. Terapkan tarif minimum sebagai langkah terakhir hanya apabila ada durasi pemakaian di luar cakupan paket. Sesi dengan durasi nol atau sesi yang seluruhnya tertutup paket prabayar berbiaya Rp 0. Bonus top-up digunakan untuk pengisian saldo dan berdiri sendiri dari perhitungan biaya sesi.

Pita waktu memakai hari mulainya. Tarif Jumat pukul 22.00–06.00 berlaku sampai Sabtu pukul 06.00. Tepat pukul 06.00, tarif yang berlaku sesudah pita malam mulai digunakan. Jika jam mulai dan selesai sama, pita mencakup satu hari lokal dari jam mulai pada hari yang dipilih.

## Contoh perhitungan

### Satu detik dan batas pita waktu

Pada tarif Rp 5.000 per jam dengan satuan satu menit dan mode Ke atas, sesi satu detik ditagih satu menit. Hasil Rp 5.000 ÷ 60 dibulatkan menjadi **Rp 84**.

Untuk satuan lima menit dalam mode Ke atas, sesi pukul 18.57–19.01 ditagih hingga pukul 19.02. Jika tarif Rp 6.000 per jam berlaku sampai pukul 19.00 dan tarif Rp 12.000 per jam berlaku sesudahnya, tiga menit pertama berbiaya Rp 300 dan dua menit berikutnya Rp 400. Totalnya **Rp 700**.

### Paket dan kelebihan waktu

Paket tiga jam seharga Rp 12.000 diaktifkan pukul 20.00 dan berlaku penuh sampai pukul 23.00. Jika sesi selesai pukul 23.30, kelebihan 30 menit pada tarif Rp 6.000 per jam menambah Rp 3.000. Dengan satuan penagihan satu menit, totalnya **Rp 15.000**. Jika paket sudah dibayar, tambahan yang ditagih hanya **Rp 3.000**.

### Diskon berturut-turut dan tarif minimum

Untuk biaya awal Rp 20.005, diskon member 10% membuat jumlah yang dibayar turun menjadi Rp 18.004 setelah pembulatan. Kupon 10% menurunkannya lagi menjadi Rp 16.203. Dengan tarif minimum Rp 17.000, tagihan akhir menjadi **Rp 17.000**.

## Sisa waktu dari saldo

Perkiraan sisa waktu mencari durasi terpanjang yang bisa dibeli dengan saldo saat ini, mulai dari waktu server yang diberikan. Bila seluruh tarif efektif per jam bernilai Rp 0 (termasuk diskon 100%) dan syarat biaya tetap/tarif minimum terpenuhi, hasil langsung ditandai tanpa batas tanpa menelusuri segmen. Untuk tarif berbayar, pencarian dibatasi maksimum 30 hari ke depan. Perubahan tarif mendatang ikut dihitung. Jika jadwal berikutnya belum memiliki tarif, perkiraan berhenti pada batas durasi yang masih dapat dihitung. Jika saldo berada di bawah tarif minimum, sisa waktu yang bisa dibeli adalah nol.

Perkirakan satu sesi sebagai satu rentang waktu. Pada tarif tetap dengan pembulatan Ke atas dan tanpa penyesuaian per sesi, dua perkiraan terpisah dapat menambah pembulatan. Kupon nominal juga berlaku satu kali pada setiap perkiraan. Misalnya, kupon Rp 100 untuk satu sesi berbiaya Rp 1.000 menghasilkan Rp 900. Jika sesi itu dibuat menjadi dua perkiraan masing-masing Rp 500 dengan kupon yang sama, jumlah kedua hasilnya menjadi Rp 800.
