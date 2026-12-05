# Pucaci: Spesifikasi Efek Tebasan Keris (Keris Slash VFX)

Dokumen ini adalah instruksi untuk membuat efek visual (VFX) saat karakter menyerang dengan **keris** di game **Pucaci**. Baca seluruhnya sebelum mulai bekerja.

## 1. Konteks Proyek

- **Game:** Pucaci, co-op horor-komedi bertema kampung malam. Suasana gelap, hangat, sedikit konyol, bukan gore.
- **Engine:** Unity 2022.3 LTS (cek `ProjectSettings/ProjectVersion.txt`), **Universal Render Pipeline (URP)**.
- **Multiplayer:** proyek sedang dibangun dengan Mirror. VFX ini **hanya kosmetik** dan tidak boleh memengaruhi logika game.
- **Yang sudah ada:** karakter dengan animasi serangan memakai keris. Kamu harus menemukan sendiri di mana keris, animasi serangan, dan skrip serangannya berada (lihat Langkah 0).

## 2. Referensi Visual

Saya akan melampirkan satu gambar referensi: tebasan pedang berbentuk **lengkungan besar** berwarna ungu dan biru kehijauan, dengan glow kuat dan tekstur seperti aliran energi yang memudar dari kepala ke ekor.

**Ambil hanya konsepnya** (lengkung tipis yang menyapu dan memudar), tetapi dengan perbedaan penting berikut. Referensi itu **terlalu berlebihan** untuk game ini.

| Aspek | Referensi | Yang saya mau |
|---|---|---|
| **Warna** | Ungu dan biru kehijauan | **Merah** (lihat palet di bawah). **Tidak boleh ada ungu, biru, atau cyan.** |
| **Ukuran** | Raksasa, menutupi sebagian besar layar | **Kecil dan halus**, sebanding dengan keris |
| **Ketebalan** | Sangat tebal dan lebar | **Tipis**, runcing di ujung |
| **Glow** | Sangat terang, bloom kuat | **Lembut**, hanya menambah kesan, bukan menyilaukan |
| **Durasi** | Panjang dan dramatis | **Singkat dan cepat** (kurang dari 0,4 detik total) |
| **Kesan** | Efek fantasi aksi | **Tradisional, tajam, sedikit seram**, cocok dengan keris dan horor kampung |

Jika gambar tidak terlampir, ikuti deskripsi di atas.

## 3. Aturan Kerja (Wajib Dipatuhi)

1. **Langkah 0 adalah audit.** Sebelum membuat apa pun, temukan: prefab/objek karakter, GameObject keris (atau tulang tangan tempat keris menempel), animator dan klip animasi serangan, serta skrip yang memicu serangan. Laporkan temuanmu singkat, lalu lanjut. Jika **tidak ada** skrip atau animasi serangan sama sekali, **berhenti dan tanyakan** sebelum membuat sistem serangan.
2. Semua file baru ditaruh di `Assets/_Game/VFX/KerisSlash/`. **Jangan mengubah, memindahkan, atau menghapus** aset sample/template Unity, folder `Assets/Mirror`, atau scene lain.
3. **Jangan memasang paket baru** tanpa bertanya. Dilarang memakai **VFX Graph** kecuali paketnya sudah terpasang dan saya setujui. Gunakan fitur bawaan: **Particle System**, **Trail Renderer**, mesh prosedural, dan material URP. **Shader Graph** boleh dipakai hanya jika paketnya sudah ada di proyek (cek Package Manager). Jika tidak ada, gunakan shader bawaan URP.
4. **Jangan memakai aset berhak cipta** (tekstur, mesh, efek dari internet atau Asset Store) tanpa lisensi jelas. Hasilkan tekstur sederhana (gradien, noise) lewat kode atau Editor script. Catat sumber aset apa pun di `Assets/_Game/CREDITS_ASSETS.md`.
5. **Jangan menjalankan `git commit` atau `git push`.** Saya yang akan commit.
6. VFX **tidak boleh** memakai `NetworkIdentity`. Pemicunya adalah skrip serangan yang sudah ada. Jika serangan dijalankan lewat Mirror, efek diputar di semua klien lewat event yang sudah ada atau yang kamu usulkan, tapi **jangan mengubah logika serangan** tanpa bertanya.
7. Tidak boleh ada error atau warning merah di Console. Tidak boleh ada path absolut di kode.
8. Jika ada keputusan yang tidak jelas, **pilih opsi paling sederhana** dan catat asumsinya di laporan.

## 4. Spesifikasi Visual

### 4.1 Palet warna (merah saja)

| Peran | Warna |
|---|---|
| Inti terang (bagian paling terang di kepala tebasan) | `#FF6B5A` |
| Warna utama tebasan | `#D81E1E` |
| Tepi gelap / ekor memudar | `#5A0A0A` |
| Percikan | `#FF8A70` sampai `#C81E1E` |

Tidak ada warna pelengkap (biru, ungu, hijau). Efek harus terbaca jelas sebagai **merah** di tengah suasana malam yang gelap.

### 4.2 Ukuran dan waktu (relatif terhadap panjang bilah keris)

Ukur panjang bilah keris dari model aslinya (jangan menebak). Semua ukuran berikut diskalakan darinya, dan harus ada pengali di Inspector.

| Parameter | Nilai awal |
|---|---|
| Radius lengkung tebasan | **1,0 sampai 1,3 kali** panjang bilah |
| Lebar maksimum di tengah | **15 sampai 25 persen** panjang bilah, meruncing ke nol di kedua ujung |
| Sudut sapuan | **100 sampai 130 derajat** |
| Waktu muncul sampai penuh | sekitar **0,08 detik** |
| Waktu memudar | sekitar **0,15 sampai 0,25 detik** |
| Total durasi | **kurang dari 0,4 detik** |
| Bloom (jika diatur) | **lembut**, jangan menaikkan bloom global secara drastis |

### 4.3 Komponen efek

**Wajib (Tier A):**

1. **Trail Renderer** pada ujung bilah keris. Lebar mengecil ke ujung, warna gradien dari `#FF6B5A` ke `#5A0A0A`, hidup sekitar 0,15 sampai 0,25 detik, aktif hanya selama ayunan.
2. **Particle System percikan** kecil: sekitar **8 sampai 14 partikel** per tebasan, ukuran sangat kecil, hidup 0,2 sampai 0,35 detik, bergerak mengikuti arah ayunan lalu memudar. **Max Particles tidak lebih dari 60.**
3. **Cahaya titik merah singkat** (Point Light) di ujung keris: intensitas rendah, jangkauan sekitar 2 sampai 3 meter, menyala hanya sekitar 0,1 sampai 0,15 detik. Sediakan toggle untuk mematikannya.

**Diutamakan (Tier B), kerjakan setelah Tier A berjalan:**

4. **Lengkung tebasan (arc swoosh)** berupa mesh prosedural berbentuk bulan sabit tipis yang dibuat lewat kode, dengan koordinat UV memanjang sepanjang lengkung. Material **Additive** (atau Alpha Blend) dengan masking gradien: terang di kepala, memudar ke ekor, dengan aliran noise tipis yang bergeser. Muncul cepat lalu memudar sesuai waktu di 4.2.
5. **Variasi kombo:** parameter `comboIndex` membalik arah sapuan (kiri ke kanan, lalu kanan ke kiri) agar tidak monoton.

**Opsional (jangan dikerjakan kecuali sisa waktu):** asap atau kabut gelap tipis di belakang tebasan, percikan saat mengenai target.

### 4.4 Catatan material URP

- Gunakan shader URP bawaan, misalnya **Universal Render Pipeline/Particles/Unlit** dengan **Surface Type: Transparent** dan **Blending Mode: Additive** (atau Alpha). Jangan memakai shader Built-in.
- Gunakan `Material` bersama (jangan buat instance per tebasan).
- Pastikan efek tidak "pink" (shader tidak kompatibel) dan terlihat benar di game view.

## 5. Struktur Folder dan Skrip

```
Assets/_Game/VFX/KerisSlash/
  Prefabs/KerisSlashVFX.prefab
  Materials/
  Textures/            (jika perlu tekstur hasil generate)
  Scripts/
    KerisSlashVfx.cs
    ArcMeshBuilder.cs   (Tier B)
```

Gunakan namespace `Pucaci.VFX`.

### 5.1 API skrip `KerisSlashVfx`

```csharp
namespace Pucaci.VFX
{
    public class KerisSlashVfx : MonoBehaviour
    {
        public void Play(int comboIndex = 0);  // memutar tebasan, arah ditentukan comboIndex
        public void Stop();                    // menghentikan segera
    }
}
```

Field yang bisa diatur di Inspector:

- `bladeLength` (otomatis dihitung dari model jika memungkinkan, atau bisa diisi manual)
- `sizeMultiplier` (default 1.0)
- `intensity` (default 1.0, memengaruhi kecerahan dan jumlah percikan)
- `useLight` (default aktif)
- `colorCore`, `colorMain`, `colorEdge` (default sesuai palet 4.1)

### 5.2 Cara pemicu

- Pasang prefab `KerisSlashVFX` sebagai anak dari objek keris atau titik tangan (socket), sehingga ikut bergerak.
- Panggil `Play()` dari **Animation Event** pada klip serangan di waktu ayunan dimulai. Ingat: fungsi yang dipanggil Animation Event harus berada di **GameObject yang sama dengan Animator**. Jika skrip VFX ada di objek lain, buat penerus kecil (relay) di objek Animator.
- Alternatif jika serangan sudah punya event atau fungsi serangan sendiri: panggil dari sana.
- Efek **tidak boleh** menyala terus. Hanya selama ayunan.

## 6. Performa dan Kualitas

- Tidak boleh ada alokasi memori berulang tiap tebasan (hindari `new`, `Instantiate`, atau `Destroy` per serangan). Gunakan **satu instance** yang diputar ulang.
- Total partikel aktif dari efek ini tidak lebih dari **60**.
- Hanya **satu** Point Light per efek.
- Tidak boleh ada lonjakan frame yang terasa saat menyerang. Uji dengan serangan berulang cepat.
- Efek tetap terbaca jelas pada malam yang gelap (cek dengan pencahayaan scene `Gameplay`) dan tidak membutakan.

## 7. Kriteria Selesai (Checklist)

- [ ] Audit selesai dan dilaporkan.
- [ ] Prefab `KerisSlashVFX` ada dan terpasang pada keris.
- [ ] Tier A bekerja: trail merah, percikan kecil, dan cahaya singkat.
- [ ] Tier B bekerja (jika dikerjakan): lengkung tebasan merah yang tipis dan memudar, arah berganti sesuai `comboIndex`.
- [ ] Warnanya **merah** (tidak ada ungu, biru, atau cyan) dan ukurannya **kecil dan halus** dibanding referensi.
- [ ] Efek muncul tepat saat ayunan dan hilang kurang dari 0,4 detik.
- [ ] Tidak ada material pink atau error shader.
- [ ] Menyerang berulang cepat tidak menimbulkan lag atau error di Console.
- [ ] Efek tidak mengubah logika serangan atau jaringan.
- [ ] `CREDITS_ASSETS.md` mencatat aset pihak ketiga (atau menyatakan "tidak ada").
- [ ] Tidak ada perubahan pada aset sample/template Unity atau folder Mirror.

## 8. Urutan Pengerjaan yang Disarankan

1. Langkah 0: audit keris, animasi, dan skrip serangan.
2. Buat material dan prefab dasar, lalu Trail Renderer (Tier A.1).
3. Tambahkan percikan dan cahaya singkat (Tier A.2 dan A.3).
4. Hubungkan ke ayunan lewat Animation Event dan uji.
5. Tambahkan lengkung tebasan prosedural (Tier B) dan variasi kombo.
6. Sesuaikan ukuran, warna, dan durasi sampai halus (bukan berlebihan).
7. Uji serangan berulang, cek Console, dan rapikan.

## 9. Laporan Akhir yang Diminta

1. Temuan audit (lokasi keris, animasi, skrip serangan, panjang bilah yang diukur).
2. Daftar file yang dibuat atau diubah.
3. Asumsi yang kamu ambil.
4. Kriteria yang sudah terpenuhi dan yang belum.
5. Cara saya mengatur ukuran, warna, dan intensitas di Inspector.
6. Pertanyaan atau keputusan yang butuh jawaban saya.
