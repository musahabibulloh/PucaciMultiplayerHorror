# Perbaikan Sinkronisasi Multiplayer: Tampilan Remote Player

Dokumen ini adalah brief untuk AI agent. Baca seluruhnya sebelum mengubah kode apa pun.

---

## 0. Info proyek (diisi pemilik game)

Isi yang diketahui. Kalau ada yang kosong, agent wajib mencarinya sendiri dari kode dan menuliskannya di laporan.

- Engine dan versi:
- Library netcode (Netcode for GameObjects / Mirror / Photon / Fish-Net / Unreal Replication / Godot Multiplayer / lainnya):
- Topologi (listen-server/host, dedicated server, peer-to-peer):
- Model authority gerakan (owner-authoritative, server-authoritative, belum tahu):
- File/prefab utama (player prefab, script movement, script senter):
- Cara menjalankan tes 2 pemain:
- Perbaikan yang sudah dicoba sebelumnya dan hasilnya:
  - (contoh: sudah menaikkan Y spawn, hasil tidak berubah)
- Detail gejala melayang (gejala 4): apakah karakter tetap melayang sampai pemain itu bergerak lagi? Objek yang dinaiki berupa apa (pohon terrain, prefab, static mesh)? Apakah karakter di-parent ke objek itu?

---

## 1. Masalah

Semua gejala terjadi di layar pemain B saat melihat pemain A (remote player). Di layar pemain A sendiri, semuanya terlihat normal.

1. **Karakter menembus tanah** di POV pemain lain (kaki/badan tenggelam ke dalam tanah).
2. **Senter tidak sinkron** di POV pemain lain (tidak menyala, tidak mati saat dimatikan, atau arahnya salah).
3. **Posisi karakter tidak sama** di POV pemain lain dibandingkan posisi sebenarnya di layar pemilik karakter.
4. **Karakter melayang setelah naik ke objek lalu turun.** Pemain A melompat ke atas pohon atau objek lain, lalu turun kembali ke tanah. Di layar A kakinya sudah di tanah, tetapi di layar pemain lain karakter A melayang, tidak berada di tanah.

**Status:** perbaikan sebelumnya sudah dicoba, tetapi gejala 1 sampai 3 masih sama, dan gejala 4 baru ditemukan. Artinya akar masalahnya belum ditemukan. Jangan mengulang pendekatan yang sama dan jangan menambal gejala.

---

## 2. Aturan kerja agent

1. **Jangan menebak.** Baca kode dan buktikan penyebabnya dengan log atau debug overlay sebelum mengubah logika.
2. **Cari akar masalah, bukan hack.** Dilarang menaikkan/menurunkan Y dengan angka ajaib, menambah offset manual, atau mematikan collider hanya supaya gejalanya hilang. Offset hanya boleh ada kalau penyebabnya terbukti (misalnya perbedaan pivot) dan nilainya diturunkan dari data, bukan ditebak.
3. **Kerjakan berurutan:** posisi (bagian 5) dulu, lalu tembus tanah (bagian 6), lalu melayang (bagian 7), lalu senter (bagian 8). Tembus tanah, melayang, dan posisi sering berasal dari akar yang sama.
4. **Satu perubahan, satu verifikasi.** Setelah setiap perubahan, jalankan tes 2 instance (bagian 10) dan catat hasilnya.
5. **Jangan menghapus fitur** yang sudah jalan (gerakan lokal, crouch, animasi, dsb.) dan jangan merombak arsitektur besar-besaran tanpa alasan kuat. Kalau perombakan memang perlu, jelaskan alasannya di laporan.
6. **Jangan ubah** file di luar yang berkaitan dengan gerakan, replikasi, dan senter, kecuali terbukti perlu.
7. Jika ada hal yang tidak bisa ditentukan dari kode (misalnya engine tidak bisa dijalankan di lingkungan agent), katakan terus terang di laporan dan berikan langkah tes manual untuk pemilik game.

---

## 3. Langkah A: Petakan sistemnya

Sebelum diagnosis, tulis peta singkat (boleh di bagian atas laporan):

- Komponen/script yang **menggerakkan** karakter (input, physics, CharacterController/Rigidbody/CharacterMovement).
- Komponen/script yang **mereplikasi posisi dan rotasi** (NetworkTransform, SyncVar, RPC, serialize manual, dsb.).
- Siapa **pemegang authority** posisi: owner, server, atau keduanya?
- Komponen/script **senter**: di mana light-nya ditempel (kepala, kamera, tangan, tulang), siapa yang mengubah on/off, dan bagaimana arahnya ditentukan.
- Komponen yang **hanya ada di owner** (kamera, input, UI). Banyak bug remote berasal dari kode yang diam-diam bergantung pada komponen ini.
- Ada tidaknya **script yang sama berjalan di owner dan remote** tanpa pengecekan authority (`IsOwner`, `isLocalPlayer`, `photonView.IsMine`, `HasAuthority`, `is_multiplayer_authority()`, dsb.).
- Apakah player pernah **di-parent** ke objek lain (platform, pohon, objek yang dipijak), dan di mana parent itu diatur dan dilepas.
- Dari mana **geometri dunia** (pohon, batu, props) berasal: ditaruh di scene, di-spawn oleh server, atau dibuat lokal dengan seed acak. Pastikan sama di semua instance.

---

## 4. Langkah B: Tambahkan diagnostik dulu

Buat debug overlay atau log sementara (mudah dimatikan dengan satu flag) yang menampilkan, untuk setiap pemain, setiap beberapa frame:

- Posisi world milik owner (nilai yang sebenarnya).
- Posisi world yang dilihat di klien lain untuk pemain yang sama.
- Selisih keduanya (jarak total dan selisih per sumbu, terutama Y).
- Apakah komponen physics/gravity/movement **aktif di instance remote**.
- Status senter: nilai `isOn` di owner vs di remote, dan arah (forward) light di kedua sisi.
- Nilai local vs world position dan nama parent object.
- Flag grounded, kecepatan vertikal, dan **waktu sejak update posisi terakhir diterima** di remote.
- Pada skenario naik objek lalu turun: catat Y owner dan Y remote tiap 0,5 detik, **sampai 10 detik setelah owner diam di tanah**.

Jalankan 2 instance, biarkan pemain A diam, lalu berjalan, lalu lompat/crouch, dan baca angkanya. Pola angka biasanya langsung menunjukkan penyebabnya:

| Pola yang terlihat | Dugaan penyebab |
|---|---|
| Y remote turun terus saat A diam | Remote menjalankan gravity/physics sendiri |
| Selisih Y konstan (misalnya sekitar setengah tinggi kapsul) | Beda pivot / offset model antara owner dan remote |
| Posisi remote melompat-lompat atau tertinggal jauh | Interpolasi salah, tick rate rendah, atau dua sumber menulis posisi |
| Posisi benar di XZ, salah di Y | Sumbu Y tidak ikut disinkronkan atau dikuantisasi |
| Posisi benar saat diam, salah saat bergerak | Interpolasi/extrapolation atau mismatch tick |
| Posisi benar kalau tanpa parent, salah kalau di platform | Local space vs world space |
| Y remote tetap tinggi setelah A turun, baru benar saat A bergerak lagi | Update terakhir tidak dikirim/diterima (sleep, threshold, paket hilang) |
| Selisih Y sama dengan tinggi objek yang tadi dinaiki | Parent tidak dilepas, atau local space relatif ke objek |
| Y remote naik/turun pelan terus setelah A mendarat | Extrapolation memakai velocity lama |
| Posisi root sama tetapi model tampak mengambang | State animator (grounded/fall/jump) tidak sinkron |

---

## 5. Bug 3: Posisi tidak sama di POV pemain lain

Periksa semua kemungkinan berikut dan catat mana yang terbukti:

1. **Dua sumber menulis posisi.** Contoh: script movement lokal dan komponen sync posisi sama-sama mengubah transform di instance remote, sehingga saling menimpa.
2. **Gerakan lokal tetap berjalan di remote.** Input, gravity, dan movement hanya boleh berjalan di pemegang authority. Di instance remote, karakter hanya boleh mengikuti data yang diterima.
3. **Yang disinkronkan bukan root.** Posisi yang dikirim berasal dari kamera, kepala, atau child object, bukan dari root player. Ini membuat selisih saat crouch, head bob, atau animasi.
4. **Perbedaan pivot.** Pivot di kaki vs di tengah kapsul vs di model. Posisi yang dikirim dan posisi yang diterapkan harus mengacu pada titik yang sama.
5. **Local vs world space.** Pastikan konsisten, terutama kalau player pernah di-parent ke objek bergerak.
6. **Sumbu atau presisi.** Pastikan X, Y, Z semuanya direplikasi dan tidak ada threshold/kuantisasi yang terlalu kasar.
7. **Interpolasi.** Jangan men-set posisi mentah setiap frame dari data jarang. Gunakan interpolasi/snapshot buffering yang benar, dengan waktu yang konsisten. Periksa `Lerp` dengan alpha yang salah (misalnya alpha konstan tanpa `deltaTime`).
8. **Spawn dan teleport.** Posisi spawn atau teleport harus diterapkan oleh pihak yang berwenang, dan komponen yang bisa menimpa transform (misalnya CharacterController di Unity) harus ditangani dengan benar saat teleport.
9. **Rotasi.** Yaw dan pitch yang direplikasi harus jelas: yaw ke root, pitch hanya ke kepala/senter. Jangan mereplikasi rotasi kamera lokal ke root.
10. **Urutan eksekusi.** Update, LateUpdate, FixedUpdate, atau tick jaringan yang saling bertabrakan bisa membuat nilai lama menimpa nilai baru.

**Perbaikan yang diharapkan:** satu sumber kebenaran (single source of truth) untuk posisi, satu jalur penerapan di remote, dan semua sistem lain (animasi, senter, kamera) mengikuti dari sana.

---

## 6. Bug 1: Karakter menembus tanah di POV pemain lain

Penyebab yang paling sering, periksa satu per satu:

1. **Proxy remote masih disimulasikan physics.** Rigidbody non-kinematic, CharacterController, atau CharacterMovement aktif di instance remote, sehingga gravity menarik karakter ke bawah sementara data posisi terus menimpanya. Instance remote harus dalam mode kinematic/tidak disimulasikan secara lokal.
2. **Selisih pivot** (lihat bagian 5, poin 4). Posisi dari owner mengacu ke tengah kapsul, tetapi di remote diterapkan sebagai posisi kaki, atau sebaliknya.
3. **Tinggi kapsul/collider berubah tapi tidak disinkronkan.** Crouch, slide, atau prone mengubah height dan center di owner saja.
4. **Root motion ganda.** Animator di remote menerapkan root motion di atas posisi yang sudah disinkronkan.
5. **Foot IK / ground snapping** berjalan di remote dan melawan posisi yang diterima.
6. **Nilai Y salah sumber.** Y diambil dari kamera/kepala, atau tidak direplikasi sama sekali sehingga Y remote berasal dari simulasi lokal.
7. **Komponen yang menimpa posisi saat spawn** (misalnya spawn point di bawah tanah, atau teleport tanpa menonaktifkan komponen yang menimpa transform).
8. **Layer/collision di remote** berbeda dengan di owner sehingga ground tidak dianggap solid, atau collider ground belum termuat di sisi klien saat player muncul.

**Perbaikan yang diharapkan:** remote player tidak menjalankan gravity/physics/input sendiri dan kakinya berada di ketinggian yang sama persis dengan di layar owner, tanpa offset manual.

---

## 7. Bug 4: Karakter melayang setelah naik ke pohon/objek lalu turun ke tanah

Gejala: pemain A melompat ke atas pohon atau objek lain, lalu turun ke tanah. Di layar A kaki sudah di tanah, di layar pemain lain karakter A melayang.

**Amati dulu di layar B, lalu cocokkan dengan dugaan:**

- Melayang bertahan sampai A bergerak lagi, lalu baru koreksi sendiri: update posisi terakhir tidak terkirim/terproses (penyebab 1, 2, 5).
- Selisih Y kira-kira sama dengan tinggi objek yang tadi dinaiki: parenting atau local space (penyebab 3), atau geometri objek tidak sama (penyebab 4).
- Posisi root benar tetapi model tampak mengambang: animator tidak sinkron (penyebab 7).
- Terjadi juga saat hanya lompat di tanah datar: masalah lompat/mendarat secara umum. Terjadi hanya dengan objek: masalah objek (collider, parent, geometri).

**Penyebab yang perlu diperiksa:**

1. **Update terakhir saat mendarat tidak sampai atau tidak pernah dikirim.** Sync hanya mengirim saat posisi berubah melebihi threshold, atau berhenti mengirim saat velocity nol atau Rigidbody tidur (sleep). Kalau paket pendaratan unreliable dan hilang, remote berhenti di Y lama. Perbaikan: kirim state akhir secara reliable saat berhenti/mendarat, dan/atau kirim snapshot penuh periodik (misalnya 5 sampai 10 Hz) walau tidak ada perubahan.
2. **Extrapolation memakai velocity lama.** Velocity vertikal dari fase lompat tetap dipakai remote untuk memprediksi, sehingga karakter terus naik atau menggantung. Reset velocity saat grounded, dan batasi lama extrapolation.
3. **Parenting.** Saat mendarat di objek, karakter di-parent ke objek itu (atau ke platform) di sebagian instance saja, atau tidak dilepas saat turun. Posisi yang dikirim dalam local space jadi relatif ke parent, dan hasilnya terlihat selisih setinggi objek. Cek `transform.parent` di owner dan remote. Kalau parenting tidak perlu, hilangkan. Kalau perlu, replikasi parent dengan benar, lepaskan saat turun, dan pakai satu ruang koordinat yang konsisten.
4. **Geometri dunia tidak sama antar instance.** Pohon/objek punya collider di sisi owner tetapi tidak ada, berbeda posisi, atau belum termuat di server atau klien lain (spawn lokal dengan seed berbeda, collider terrain tree yang dimuat belakangan, layer collision berbeda). Pada model server-authoritative atau yang memakai rekonsiliasi, server bisa menganggap pemain masih di atas objek atau jatuh menembus, lalu mengoreksi Y ke nilai yang salah. Pastikan semua yang bisa dipijak identik dan ada di server dan semua klien.
5. **Koreksi/rekonsiliasi yang salah.** Koreksi hanya diterapkan jika selisih melebihi threshold sehingga selisih Y kecil dibiarkan, atau koreksi hanya menyentuh XZ, atau client-side prediction memakai state server yang basi.
6. **Ground check/snapping di remote.** Remote menjalankan raycast ke bawah dan menempel ke permukaan terakhir yang dikenali (objek tadi), atau flag grounded di remote macet sehingga logika mendarat tidak pernah berjalan. Remote tidak boleh menentukan ketinggiannya sendiri.
7. **State animator tidak sinkron.** Parameter grounded/jump/fall tidak direplikasi atau macet, sehingga model memainkan pose melayang atau ada offset Y animasi walau posisi root benar. Replikasi sebagai state (bukan trigger sekali jalan).

**Perbaikan yang diharapkan:** setelah A turun ke tanah dan berdiri diam, Y di layar B sama dengan Y di layar A (dalam toleransi) **tanpa A perlu bergerak lagi**.

---

## 8. Bug 2: Senter tidak sinkron di POV pemain lain

Periksa:

1. **State hanya lokal.** On/off dikirim sebagai event sekali jalan (RPC) tanpa state yang tersimpan, sehingga pemain yang bergabung belakangan atau paket yang terlewat membuat status berbeda. Gunakan variabel state yang direplikasi (NetworkVariable, SyncVar, replicated property, synchronizer, dsb.) sebagai sumber kebenaran, lalu terapkan ke light lewat hook/callback perubahan **dan** saat spawn (state awal).
2. **Light bergantung pada komponen yang hanya ada di owner.** Senter ditempel ke kamera lokal yang tidak ada di remote. Tempelkan light ke objek yang ada di semua instance (kepala/tangan/tulang karakter), bukan ke kamera lokal.
3. **Arah tidak direplikasi.** Remote tidak tahu pitch (naik/turun) pemain. Replikasi pitch atau aim direction (nilai kecil, dikirim berkala) dan terapkan ke transform light atau tulang kepala di remote.
4. **Script senter dinonaktifkan untuk non-owner** (misalnya `if (!IsOwner) return;` di tempat yang juga mengatur visual light), sehingga visual di remote tidak pernah diperbarui. Pisahkan: **input** hanya untuk owner, **visual** untuk semua.
5. **Light remote ter-culling atau dimatikan.** Periksa culling mask, layer, shadow settings, light budget, dan apakah component light/volumetric di prefab remote aktif.
6. **Komponen terkait ikut tersinkron.** Material emission, lensa/cone, suara klik, baterai, dan efek lain harus mengikuti state yang sama.
7. **Urutan inisialisasi.** Callback state tiba sebelum referensi light terisi (null/belum di-instantiate) sehingga perubahan awal hilang.

**Perbaikan yang diharapkan:** senter di layar pemain lain menyala/mati sesuai pemiliknya (termasuk untuk pemain yang bergabung belakangan), dan arah cahayanya mengikuti arah pandang pemilik secara wajar.

---

## 9. Petunjuk per engine

Gunakan yang relevan, abaikan sisanya.

- **Unity + Netcode for GameObjects:** periksa NetworkTransform (authority owner vs server, sumbu yang disinkronkan, interpolate, in-local-space). Nonaktifkan CharacterController/Rigidbody simulasi di non-owner. Gunakan `NetworkVariable<bool>` untuk senter dengan izin tulis yang benar.
- **Unity + Mirror:** periksa NetworkTransform (client authority), `isLocalPlayer`/`isOwned`, serta `SyncVar` dengan hook untuk senter.
- **Unity + Photon (PUN/Fusion):** periksa PhotonTransformView atau `OnPhotonSerializeView`, pengecekan `photonView.IsMine`. Untuk senter, gunakan custom properties atau state yang di-serialize agar late joiner tetap benar.
- **Unity + Fish-Net:** periksa NetworkTransform, `IsOwner`, dan `SyncVar<T>`.
- **Unreal:** periksa Replicate Movement, CharacterMovementComponent pada simulated proxy, `ReplicatedUsing` + `OnRep` untuk senter, serta `GetBaseAimRotation()` untuk pitch. Pastikan light ditempel ke mesh/komponen yang ada di simulated proxy.
- **Godot:** periksa konfigurasi `MultiplayerSynchronizer`, `set_multiplayer_authority`, dan `is_multiplayer_authority()` pada script movement. Jangan jalankan physics/input di node non-authority.
- **Lainnya:** terapkan prinsip yang sama (satu authority, remote hanya mengikuti, state direplikasi, bukan event).

---

## 10. Verifikasi (wajib sebelum dinyatakan selesai)

Jalankan 2 instance (host + client, atau 2 klien). Ulangi juga dengan latency buatan (sekitar 100 sampai 200 ms dan packet loss 1 sampai 2 persen) kalau bisa disimulasikan.

Kriteria lulus:

- [ ] Pemain A diam selama 60 detik: Y di layar B **tidak berubah** dan kaki tidak masuk tanah.
- [ ] Pemain A berjalan di tanah datar, tangga, dan lereng: kaki tetap di permukaan di layar B.
- [ ] Pemain A lompat, mendarat, crouch, dan berdiri: tidak ada tembus tanah atau lompatan posisi di layar B.
- [ ] Pemain A lompat ke atas pohon dan objek lain (batu, kotak, dsb.), diam 10 detik di atas, lalu turun ke tanah dan diam 60 detik: di layar B karakter berada di atas objek saat A di atas, dan **di tanah, tidak melayang**, saat A di tanah, tanpa perlu A bergerak lagi.
- [ ] Pemain A jatuh dari ketinggian dan berjalan turun dari tepi objek: posisi Y di layar B akhirnya sama dengan di layar A.
- [ ] Jika ada platform bergerak: naik dan turun darinya tidak meninggalkan selisih posisi.
- [ ] Selisih posisi owner vs remote saat diam di bawah sekitar 0,05 unit; saat bergerak tetap kecil dan stabil (tidak terus membesar), dan tidak ada snap besar yang terlihat.
- [ ] Arah hadap (yaw) di layar B sama dengan layar A.
- [ ] Senter: nyala, mati, nyala lagi, tiga kali berturut-turut tersinkron di layar B.
- [ ] Senter: arah cahaya di layar B mengikuti arah pandang A (naik/turun/kiri/kanan).
- [ ] Pemain yang **bergabung belakangan** langsung melihat status senter dan posisi yang benar.
- [ ] Berlaku dua arah: A melihat B dan B melihat A sama baiknya.
- [ ] Tidak ada error atau warning baru di konsol.
- [ ] Gerakan, animasi, dan senter di layar pemilik sendiri tetap berfungsi seperti sebelumnya.

Pastikan semua debug overlay/log sementara dimatikan atau dihapus setelah selesai (atau disembunyikan di balik flag debug).

---

## 11. Format laporan akhir

Tulis laporan singkat dengan struktur ini:

1. **Peta sistem** (ringkas, dari bagian 3).
2. **Akar masalah** untuk masing-masing dari 4 gejala: apa penyebabnya, bukti yang ditemukan (log/angka), dan lokasinya (`file:baris`).
3. **Perubahan yang dibuat**: daftar file dan ringkasan tiap perubahan.
4. **Hasil verifikasi**: centang kriteria bagian 10 satu per satu, jujur mana yang lulus dan mana yang belum.
5. **Risiko dan sisa masalah**: apa yang belum bisa dipastikan.
6. **Langkah tes manual** untuk pemilik game, jika ada yang tidak bisa diuji oleh agent.
