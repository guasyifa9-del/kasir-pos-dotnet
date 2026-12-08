using KasirApp.Data.Entities;
using KasirApp.Data.Repositories;

namespace KasirApp.Web.Services
{
    /// <summary>
    /// Membangun byte ESC/POS struk dari data transaksi Sale.
    /// Logika diambil dari _StrukPartial.cshtml (kasir/shift, jasa, kredit, void)
    /// tanpa mengubah partial view tersebut.
    /// </summary>
    public class ReceiptBuilder
    {
        private readonly IConfiguration _config;
        private readonly LogoCache _logoCache;

        public ReceiptBuilder(IConfiguration config, LogoCache logoCache)
        {
            _config = config;
            _logoCache = logoCache;
        }

        /// <summary>
        /// Bangun byte ESC/POS untuk struk penjualan.
        /// </summary>
        public byte[] BuildSaleReceipt(Sale sale, PrinterSettingsModel settings, IUnitOfWork unitOfWork)
        {
            int cols = settings.Columns;
            var b = new EscPosBuilder(cols);
            b.Init();

            // ----- Store Profile -----
            var storeName = _config["StoreProfile:StoreName"] ?? "Gaya Cell";
            if (storeName.ToLower() == "gaya cell") storeName = "Gaya Cell";
            var storeAddress = _config["StoreProfile:Address"] ?? "Jl. Contoh No. 123, Kota Demo";
            var storePhone = _config["StoreProfile:Phone"] ?? "0812-0000-0000";

            // ----- Logo -----
            if (settings.PrintLogo)
            {
                var logo = _logoCache.GetLogo(cols);
                if (logo != null)
                {
                    b.AlignCenter();
                    b.RasterImage(logo.MonoBytes, logo.WidthPx, logo.HeightPx);
                }
            }

            // ----- Header: Nama Toko (double + bold, center) -----
            b.AlignCenter();
            b.DoubleOn().BoldOn();
            b.CenterText(storeName.ToUpper());
            b.DoubleOff().BoldOff();

            // Subtitle
            b.CenterText("POINT OF SALE SYSTEM");

            // Alamat dan telepon
            b.CenterText(storeAddress);
            b.CenterText("Telp/WA: " + storePhone);
            b.Separator();

            // ----- Kasir/Shift (logika sama dengan _StrukPartial) -----
            string kasirName = sale.User?.FullName ?? "Admin POS";
            string? shiftInfo = null;
            if (!string.IsNullOrEmpty(sale.Keterangan) && sale.Keterangan.Contains("Kasir Shift:"))
            {
                var parts = sale.Keterangan.Split('|');
                var operatorPart = parts.FirstOrDefault(p => p.Contains("Kasir Shift:"));
                if (operatorPart != null)
                {
                    var nameOnly = operatorPart.Replace("Kasir Shift:", "").Trim();
                    if (!string.IsNullOrEmpty(nameOnly))
                    {
                        var bracketIdx = nameOnly.IndexOf('[');
                        if (bracketIdx > -1)
                        {
                            kasirName = nameOnly[..bracketIdx].Trim();
                            shiftInfo = nameOnly[bracketIdx..]
                                .Replace("[", "").Replace("]", "")
                                .Replace("Luar Shift", "Shift")
                                .Replace("Shift Pagi", "Pagi")
                                .Replace("Shift Siang", "Siang")
                                .Replace("Shift Malam", "Malam")
                                .Trim();
                        }
                        else
                        {
                            kasirName = nameOnly;
                        }
                    }
                }
            }

            // ----- Work Order / Jasa Service info -----
            var serviceWorkOrders = (sale.SaleID > 0)
                ? unitOfWork.Perakitans.Find(p => p.SaleID == sale.SaleID).ToList()
                : new List<Perakitan>();

            bool hasService = serviceWorkOrders.Any() ||
                (sale.Details?.Any(d => d.Item != null &&
                    (d.Item.ItemType == "Jasa" || (d.Item.Category ?? "").Contains("Jasa"))) ?? false);

            string displayCustomerName = sale.Customer?.CustomerName ?? "";
            var customCustName = serviceWorkOrders.FirstOrDefault(w => !string.IsNullOrWhiteSpace(w.NamaPelanggan))?.NamaPelanggan;
            var customCustPhone = serviceWorkOrders.FirstOrDefault(w => !string.IsNullOrWhiteSpace(w.NoHP))?.NoHP;
            var customCustEstimasi = serviceWorkOrders.FirstOrDefault(w => !string.IsNullOrWhiteSpace(w.EstimasiSelesai))?.EstimasiSelesai;
            if (!string.IsNullOrWhiteSpace(customCustName))
                displayCustomerName = customCustName;
            else if (!string.IsNullOrWhiteSpace(sale.NamaPelanggan))
                displayCustomerName = sale.NamaPelanggan;
            else if (string.IsNullOrWhiteSpace(displayCustomerName) || displayCustomerName.Contains("Pelanggan Umum"))
                displayCustomerName = "Pelanggan Umum";

            bool allServicesDone = hasService && serviceWorkOrders.Any() &&
                serviceWorkOrders.All(w => string.Equals(w.Status, "Selesai", StringComparison.OrdinalIgnoreCase));
            DateTime? maxTanggalSelesai = serviceWorkOrders
                .Where(w => w.TanggalSelesai.HasValue)
                .Select(w => w.TanggalSelesai!.Value)
                .OrderByDescending(t => t)
                .FirstOrDefault();

            string pMethod = sale.MetodePembayaran ?? "Cash";
            bool isCredit = pMethod == "CustomerCredit" || pMethod.Contains("Kredit") || pMethod.Contains("Piutang");
            decimal sisaPiutang = (sale.Total) - (sale.Dibayar);
            if (sisaPiutang < 0) sisaPiutang = 0;

            // ----- Void banner -----
            if (sale.Status == "Void")
            {
                b.AlignCenter().BoldOn();
                b.Text(new string('*', Math.Min(cols, 30)));
                b.CenterText("TRANSAKSI DIBATALKAN");
                b.CenterText("(VOID)");
                b.CenterText("Struk ini TIDAK BERLAKU");
                b.Text(new string('*', Math.Min(cols, 30)));
                b.BoldOff();
            }

            // ----- Kredit banner -----
            if (isCredit)
            {
                b.AlignCenter().BoldOn();
                b.CenterText("*** NOTA PIUTANG/KREDIT ***");
                b.BoldOff();
            }

            // ----- Transaction Metadata -----
            b.AlignLeft();
            b.TwoColumn("No Nota:", sale.NoNota ?? "-");
            b.TwoColumn("Tanggal:", sale.TanggalTransaksi.ToString("dd/MM/yyyy HH:mm"));
            b.TwoColumn("Kasir:", kasirName);
            if (!string.IsNullOrEmpty(shiftInfo))
            {
                b.TwoColumn("", "(" + shiftInfo + ")");
            }
            b.TwoColumn("Pelanggan:", displayCustomerName);

            // Jasa info
            if (hasService)
            {
                if (!string.IsNullOrWhiteSpace(customCustPhone))
                    b.TwoColumn("No HP:", customCustPhone);
                if (!string.IsNullOrWhiteSpace(customCustEstimasi))
                    b.TwoColumn("Est.Selesai:", customCustEstimasi);
                b.TwoColumn("Status Jasa:", allServicesDone ? "Selesai" : "Diproses");
                b.TwoColumn("Selesai Pukul:", allServicesDone && maxTanggalSelesai.HasValue
                    ? maxTanggalSelesai.Value.ToString("dd/MM/yyyy HH:mm") : "-");
            }

            b.Separator();

            // ----- Daftar Item -----
            foreach (var detail in sale.Details ?? Enumerable.Empty<SaleDetail>())
            {
                string itemName = detail.Item?.ItemName ?? "Item";
                b.BoldOn();
                b.WrapLine(itemName);
                b.BoldOff();

                if (!string.IsNullOrWhiteSpace(detail.Catatan))
                {
                    b.WrapLine("  * " + detail.Catatan);
                }

                // qty x harga         subtotal
                string qtyPrice = $"  {detail.Qty} x {FormatRp(detail.HargaSatuan)}";
                string subtotal = FormatRp(detail.Subtotal);
                b.TwoColumn(qtyPrice, subtotal);

                if (detail.Diskon > 0)
                {
                    decimal discPerItem = detail.Qty > 0 ? (detail.Diskon / detail.Qty) : detail.Diskon;
                    if (detail.Qty > 1)
                    {
                        b.TwoColumn($"  Disc({FormatRp(discPerItem)}x{detail.Qty}):", "-" + FormatRp(detail.Diskon));
                    }
                    else
                    {
                        b.TwoColumn("  Disc:", "-" + FormatRp(detail.Diskon));
                    }
                }
            }

            b.Separator();

            // ----- Totals -----
            b.TwoColumn("Subtotal:", FormatRp(sale.SubTotal));

            if (sale.Diskon > 0)
            {
                b.TwoColumn("Diskon:", "-" + FormatRp(sale.Diskon));
            }
            if (sale.PPN > 0)
            {
                b.TwoColumn("PPN:", "+" + FormatRp(sale.PPN));
            }

            b.Separator('=');
            b.BoldOn().DoubleOn();
            b.TwoColumn("TOTAL:", FormatRp(sale.Total));
            b.DoubleOff().BoldOff();

            if (isCredit)
            {
                b.TwoColumn("Uang Muka:", FormatRp(sale.Dibayar));
                b.Separator();
                b.BoldOn();
                b.TwoColumn("SISA PIUTANG:", FormatRp(sisaPiutang));
                b.BoldOff();
                b.AlignCenter();
                b.Text("STATUS: BELUM LUNAS (PIUTANG)");
                b.AlignLeft();
            }
            else
            {
                b.TwoColumn("Bayar (" + pMethod + "):", FormatRp(sale.Dibayar));
                b.TwoColumn("Kembalian:", FormatRp(sale.Kembali));
            }

            b.Separator();

            // ----- Footer -----
            b.AlignCenter();
            b.BoldOn();
            b.CenterText("Terima Kasih");
            b.CenterText("Atas Kunjungan Anda!");
            b.BoldOff();
            b.CenterText("Barang yang sudah dibeli");
            b.CenterText("tidak dapat ditukar/dikembalikan");
            b.CenterText("tanpa nota resmi.");

            // Barcode nota (opsional, hanya printer 80mm yang mendukung lebar barcode dan chipset ESC/POS lengkap)
            if (settings.PrintBarcode && cols >= 48 && !string.IsNullOrWhiteSpace(sale.NoNota))
            {
                b.LineFeed();
                b.BarcodeCode128(sale.NoNota);
            }

            // Cut / feed
            b.CutOrFeed(settings.HasCutter);

            return b.Build();
        }

        /// <summary>
        /// Bangun struk tes cetak pendek.
        /// </summary>
        public byte[] BuildTestReceipt(PrinterSettingsModel settings)
        {
            int cols = settings.Columns;
            var b = new EscPosBuilder(cols);
            b.Init();

            var storeName = _config["StoreProfile:StoreName"] ?? "Gaya Cell";
            if (storeName.ToLower() == "gaya cell") storeName = "Gaya Cell";

            // Logo
            if (settings.PrintLogo)
            {
                var logo = _logoCache.GetLogo(cols);
                if (logo != null)
                {
                    b.AlignCenter();
                    b.RasterImage(logo.MonoBytes, logo.WidthPx, logo.HeightPx);
                }
            }

            b.AlignCenter();
            b.DoubleOn().BoldOn();
            b.CenterText(storeName.ToUpper());
            b.DoubleOff().BoldOff();

            b.Separator();

            b.AlignCenter();
            b.DoubleOn().BoldOn();
            b.CenterText("TES CETAK BERHASIL");
            b.DoubleOff().BoldOff();
            b.LineFeed();

            b.AlignLeft();
            b.Text("Mode   : " + settings.Mode);
            b.Text("Kolom  : " + settings.Columns);
            b.Text("Port   : " + (settings.Mode == "COM" ? settings.ComPort : settings.WindowsPrinterName));
            b.Text("Waktu  : " + DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss"));

            b.Separator();

            b.AlignCenter();
            b.CenterText("Printer siap digunakan!");

            b.CutOrFeed(settings.HasCutter);

            return b.Build();
        }

        /// <summary>
        /// Bangun byte ESC/POS untuk kwitansi pembayaran cicilan piutang.
        /// </summary>
        public byte[] BuildCicilanReceipt(CicilanPembayaran cicilan, Customer? cust, Sale? sale, PrinterSettingsModel settings)
        {
            int cols = settings.Columns;
            var b = new EscPosBuilder(cols);
            b.Init();

            // Store Profile
            var storeName = _config["StoreProfile:StoreName"] ?? "Gaya Cell";
            if (storeName.ToLower() == "gaya cell") storeName = "Gaya Cell";
            var storeAddress = _config["StoreProfile:Address"] ?? "Jl. Contoh No. 123, Kota Demo";
            var storePhone = _config["StoreProfile:Phone"] ?? "0812-0000-0000";

            // Logo
            if (settings.PrintLogo)
            {
                var logo = _logoCache.GetLogo(cols);
                if (logo != null)
                {
                    b.AlignCenter();
                    b.RasterImage(logo.MonoBytes, logo.WidthPx, logo.HeightPx);
                }
            }

            // Header Store
            b.AlignCenter();
            b.DoubleOn().BoldOn();
            b.CenterText(storeName.ToUpper());
            b.DoubleOff().BoldOff();

            b.CenterText("KWITANSI CICILAN / PIUTANG");
            b.CenterText(storeAddress);
            b.CenterText("Telp/WA: " + storePhone);
            b.Separator();

            // Data Info
            var hp = cicilan.HutangPiutang;
            string custName = cust?.CustomerName ?? "-";
            string noNota = sale?.NoNota ?? (hp != null && hp.ReferensiID > 0 ? $"NOT-{hp.ReferensiID}" : "-");

            b.AlignLeft();
            b.TwoColumn("No Bukti:", $"#CIC-{cicilan.CicilanID:D5}");
            b.TwoColumn("Tanggal:", cicilan.TanggalBayar.ToString("dd/MM/yy HH:mm"));
            b.TwoColumn("Pelanggan:", custName);
            b.TwoColumn("No Nota:", noNota);
            b.TwoColumn("Metode:", cicilan.MetodePembayaran ?? "Tunai");
            b.Separator();

            // Financial Info
            decimal utangAwal = hp?.Jumlah ?? 0;
            decimal terbayarLalu = (hp?.Terbayar ?? 0) - cicilan.JumlahDibayar;
            if (terbayarLalu < 0) terbayarLalu = 0;

            b.TwoColumn("Utang Awal:", FormatRp(utangAwal));
            b.TwoColumn("Terbayar Lalu:", FormatRp(terbayarLalu));

            b.BoldOn();
            b.TwoColumn("DIBAYAR SEKARANG:", FormatRp(cicilan.JumlahDibayar));
            b.TwoColumn("SISA UTANG:", FormatRp(cicilan.SisaSetelahBayar));
            b.BoldOff();

            string status = cicilan.SisaSetelahBayar <= 0 ? "LUNAS" : "SEBAGIAN";
            b.TwoColumn("Status Piutang:", status);

            if (!string.IsNullOrWhiteSpace(cicilan.Catatan))
            {
                b.Separator();
                b.AlignLeft();
                b.WrapLine("Catatan: " + cicilan.Catatan.Trim());
            }

            b.Separator();
            b.AlignCenter();
            b.CenterText("*** BUKTI PEMBAYARAN SAH ***");
            b.CenterText("Terima Kasih atas Kepercayaan Anda");

            b.CutOrFeed(settings.HasCutter);
            return b.Build();
        }

        /// <summary>
        /// Bangun byte ESC/POS untuk tanda terima servis / perakitan.
        /// </summary>
        public byte[] BuildPerakitanReceipt(Perakitan perakitan, PrinterSettingsModel settings)
        {
            int cols = settings.Columns;
            var b = new EscPosBuilder(cols);
            b.Init();

            // Store Profile
            var storeName = _config["StoreProfile:StoreName"] ?? "Gaya Cell";
            if (storeName.ToLower() == "gaya cell") storeName = "Gaya Cell";
            var storeAddress = _config["StoreProfile:Address"] ?? "Jl. Contoh No. 123, Kota Demo";
            var storePhone = _config["StoreProfile:Phone"] ?? "0812-0000-0000";

            // Logo
            if (settings.PrintLogo)
            {
                var logo = _logoCache.GetLogo(cols);
                if (logo != null)
                {
                    b.AlignCenter();
                    b.RasterImage(logo.MonoBytes, logo.WidthPx, logo.HeightPx);
                }
            }

            // Header Store
            b.AlignCenter();
            b.DoubleOn().BoldOn();
            b.CenterText(storeName.ToUpper());
            b.DoubleOff().BoldOff();

            b.CenterText("KWITANSI JASA / SERVICE");
            b.CenterText(storeAddress);
            b.CenterText("Telp/WA: " + storePhone);
            b.Separator();

            // Data Info
            string custName = string.IsNullOrWhiteSpace(perakitan.NamaPelanggan) ? "-" : perakitan.NamaPelanggan.Trim();
            bool isDiproses = string.Equals(perakitan.Status, "Diproses", StringComparison.OrdinalIgnoreCase);

            b.AlignLeft();
            b.TwoColumn("No Kwitansi:", perakitan.NoRakitan ?? "-");
            b.TwoColumn("Waktu Masuk:", perakitan.TanggalRakitan.ToString("dd/MM/yyyy HH:mm"));
            b.TwoColumn("Pelanggan:", custName);

            if (!string.IsNullOrWhiteSpace(perakitan.NoHP))
            {
                b.TwoColumn("No HP:", perakitan.NoHP.Trim());
            }

            if (!string.IsNullOrWhiteSpace(perakitan.EstimasiSelesai))
            {
                b.TwoColumn("Estimasi:", perakitan.EstimasiSelesai.Trim());
            }

            b.TwoColumn("Status:", isDiproses ? "Diproses" : "Selesai");

            string selesaiDisplay = perakitan.TanggalSelesai.HasValue
                ? perakitan.TanggalSelesai.Value.ToString("dd/MM/yyyy HH:mm")
                : "-";
            b.TwoColumn("Selesai Pukul:", selesaiDisplay);
            b.Separator();

            // Item Jasa / Layanan
            string serviceName = perakitan.ItemHasil?.ItemName ?? "Jasa / Service Toko";
            b.AlignLeft();
            b.WrapLine(serviceName);
            b.TwoColumn($"  Qty: {perakitan.QtyHasil}", FormatRp(perakitan.HargaPokok));

            b.Separator();

            // Total Biaya
            b.BoldOn();
            b.TwoColumn("TOTAL BIAYA JASA:", FormatRp(perakitan.HargaPokok));
            b.BoldOff();

            b.Separator();
            b.AlignCenter();
            b.CenterText("Terima Kasih Atas Kepercayaan Anda!");
            b.CenterText($"Kwitansi resmi Jasa/Service {storeName}.");

            b.CutOrFeed(settings.HasCutter);
            return b.Build();
        }

        private static string FormatRp(decimal amount)
        {
            return "Rp " + amount.ToString("N0", new System.Globalization.CultureInfo("id-ID"));
        }
    }

    /// <summary>
    /// Cache hasil konversi logo ke monokrom 1-bit.
    /// Supaya tidak diproses ulang setiap kali cetak.
    /// </summary>
    public class LogoCache
    {
        private readonly IWebHostEnvironment _env;
        private readonly object _lock = new();
        private LogoData? _logo32;
        private LogoData? _logo48;

        public LogoCache(IWebHostEnvironment env)
        {
            _env = env;
        }

        public LogoData? GetLogo(int columns)
        {
            lock (_lock)
            {
                ref LogoData? cached = ref (columns >= 48 ? ref _logo48 : ref _logo32);
                if (cached != null) return cached;

                try
                {
                    cached = ConvertLogo(columns);
                }
                catch (Exception ex)
                {
                    Console.WriteLine($"[LogoCache] Gagal konversi logo: {ex.Message}");
                    // Return null — struk tetap dicetak tanpa logo
                }
                return cached;
            }
        }

        public void Invalidate()
        {
            lock (_lock)
            {
                _logo32 = null;
                _logo48 = null;
            }
        }

        private LogoData? ConvertLogo(int columns)
        {
            if (!OperatingSystem.IsWindows()) return null;

            var logoPath = Path.Combine(_env.WebRootPath, "images", "logo.png");
            if (!File.Exists(logoPath)) return null;

            return ConvertLogoWindows(logoPath, columns);
        }

        [System.Runtime.Versioning.SupportedOSPlatform("windows")]
        private static LogoData? ConvertLogoWindows(string logoPath, int columns)
        {
            using var original = System.Drawing.Image.FromFile(logoPath);
            using var bmp = new System.Drawing.Bitmap(original);

            // Target width: ~160-200 titik untuk 58mm, ~256 titik untuk 80mm
            int targetWidth = columns >= 48 ? 256 : 192;
            // Harus kelipatan 8
            targetWidth = (targetWidth / 8) * 8;

            // Scale proporsional
            double scale = (double)targetWidth / bmp.Width;
            int targetHeight = (int)(bmp.Height * scale);

            using var resized = new System.Drawing.Bitmap(targetWidth, targetHeight);
            using (var g = System.Drawing.Graphics.FromImage(resized))
            {
                g.InterpolationMode = System.Drawing.Drawing2D.InterpolationMode.HighQualityBicubic;
                g.DrawImage(bmp, 0, 0, targetWidth, targetHeight);
            }

            // Konversi ke monokrom 1-bit (threshold hitam-putih)
            int bytesPerLine = targetWidth / 8;
            byte[] monoBytes = new byte[bytesPerLine * targetHeight];

            for (int y = 0; y < targetHeight; y++)
            {
                for (int x = 0; x < targetWidth; x++)
                {
                    var pixel = resized.GetPixel(x, y);
                    // Grayscale luminance
                    int gray = (int)(pixel.R * 0.299 + pixel.G * 0.587 + pixel.B * 0.114);
                    // Alpha: jika transparan, anggap putih (tidak cetak)
                    if (pixel.A < 128) gray = 255;
                    // Threshold: < 128 = hitam (bit 1 = cetak)
                    if (gray < 128)
                    {
                        int byteIndex = y * bytesPerLine + (x / 8);
                        int bitIndex = 7 - (x % 8); // MSB first
                        monoBytes[byteIndex] |= (byte)(1 << bitIndex);
                    }
                }
            }

            return new LogoData
            {
                MonoBytes = monoBytes,
                WidthPx = targetWidth,
                HeightPx = targetHeight
            };
        }
    }

    public class LogoData
    {
        public byte[] MonoBytes { get; set; } = [];
        public int WidthPx { get; set; }
        public int HeightPx { get; set; }
    }
}
