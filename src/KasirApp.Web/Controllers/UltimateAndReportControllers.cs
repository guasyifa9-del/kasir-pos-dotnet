using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using KasirApp.Business.DTOs;
using KasirApp.Business.Services;
using KasirApp.Data.Entities;
using KasirApp.Data.Repositories;
using KasirApp.Common.Utilities;
using KasirApp.Web.Services;

namespace KasirApp.Web.Controllers
{
    [Authorize]
    public class PerakitanController : Controller
    {
        private readonly IAssemblyService _assemblyService;
        private readonly IInventoryService _inventoryService;
        private readonly IUnitOfWork _unitOfWork;
        private readonly RawPrinterService _rawPrinterService;
        private readonly PrinterSettingsService _printerSettingsService;
        private readonly ReceiptBuilder _receiptBuilder;

        public PerakitanController(
            IAssemblyService assemblyService,
            IInventoryService inventoryService,
            IUnitOfWork unitOfWork,
            RawPrinterService rawPrinterService,
            PrinterSettingsService printerSettingsService,
            ReceiptBuilder receiptBuilder)
        {
            _assemblyService = assemblyService;
            _inventoryService = inventoryService;
            _unitOfWork = unitOfWork;
            _rawPrinterService = rawPrinterService;
            _printerSettingsService = printerSettingsService;
            _receiptBuilder = receiptBuilder;
        }

        public async Task<IActionResult> Index()
        {
            var allItems = await _inventoryService.GetAllItemsAsync();
            ViewBag.Items = allItems.Where(i => !i.IsJasaOrRakitan).ToList();
            var list = await _assemblyService.GetAssemblyListAsync();
            return View(list);
        }

        [HttpGet]
        public async Task<IActionResult> GetListJson()
        {
            var list = await _assemblyService.GetAssemblyListAsync();
            var jsonList = list.Select(r => new
            {
                rakitanId = r.RakitanID,
                noRakitan = r.NoRakitan,
                tanggalRakitanDisplay = FormatUtil.ToDisplayDate(r.TanggalRakitan),
                namaHasil = r.ItemHasil?.ItemName ?? "Produk Rakitan",
                qtyHasil = r.QtyHasil,
                hargaBahanDisplay = FormatUtil.ToRupiah(r.BiayaProduksi),
                biayaOngkosDisplay = FormatUtil.ToRupiah(r.BiayaOverhead),
                totalBiayaDisplay = FormatUtil.ToRupiah(r.HargaPokok),
                hargaPokokDisplay = FormatUtil.ToRupiah(r.HargaPokok),
                status = r.Status
            });
            return Json(jsonList);
        }

        [HttpGet]
        public async Task<IActionResult> Kwitansi(int id)
        {
            var item = await _assemblyService.GetAssemblyByIdAsync(id);
            if (item == null) return NotFound("Data perakitan tidak ditemukan.");
            return PartialView("_KwitansiPerakitanPartial", item);
        }

        [HttpPost]
        [Produces("application/json")]
        public IActionResult Create([FromBody] CreateAssemblyDto dto)
        {
            // Fitur "Perakitan Baru" sudah dihapus dari aplikasi. Jasa dibuat lewat POS.
            return Json(new { success = false, message = "Fitur ini sudah tidak dipakai. Tambahkan jasa lewat tombol + Jasa/Service di POS/Kasir." });
        }

        [HttpPost]
        public async Task<IActionResult> MarkComplete(int id)
        {
            try
            {
                var p = await _assemblyService.GetAssemblyByIdAsync(id);
                if (p == null) return Json(new { success = false, message = "Data pengerjaan tidak ditemukan." });

                if (string.Equals(p.Status, "Dibatalkan", StringComparison.OrdinalIgnoreCase))
                    return Json(new { success = false, message = "Pekerjaan ini sudah dibatalkan (transaksinya di-void), tidak bisa ditandai selesai." });

                // Jangan timpa jam selesai kalau sudah pernah ditandai selesai (mis. klik ganda / tab lain)
                if (string.Equals(p.Status, "Selesai", StringComparison.OrdinalIgnoreCase) && p.TanggalSelesai.HasValue)
                    return Json(new { success = true, tanggalSelesai = p.TanggalSelesai.Value.ToString("dd/MM/yyyy HH:mm") });

                p.Status = "Selesai";
                p.TanggalSelesai = DateTime.Now;
                
                // Update entity in DB
                _unitOfWork.Perakitans.Update(p);
                await _unitOfWork.CompleteAsync();

                return Json(new { success = true, tanggalSelesai = p.TanggalSelesai.Value.ToString("dd/MM/yyyy HH:mm") });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = ex.Message });
            }
        }

        [HttpPost]
        public async Task<IActionResult> UpdateCustomerName(int id, [FromBody] string namaPelanggan)
        {
            try
            {
                var p = await _assemblyService.GetAssemblyByIdAsync(id);
                if (p == null) return Json(new { success = false, message = "Data pengerjaan tidak ditemukan." });

                p.NamaPelanggan = (namaPelanggan ?? "").Trim();
                _unitOfWork.Perakitans.Update(p);
                await _unitOfWork.CompleteAsync();

                return Json(new { success = true, namaPelanggan = p.NamaPelanggan });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = ex.Message });
            }
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Delete(int id)
        {
            try
            {
                await _assemblyService.DeleteAssemblyAsync(id);
                TempData["Success"] = "Data pengerjaan Jasa/Service berhasil dihapus.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> DeleteBatch([FromBody] int[] ids)
        {
            try
            {
                if (ids == null || ids.Length == 0) return Json(new { success = false, message = "Tidak ada item yang dipilih." });
                int deletedCount = await _assemblyService.DeleteBatchAssemblyAsync(ids);
                return Json(new { success = true, deletedCount = deletedCount });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = ex.Message });
            }
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, DateTime> _lastPrintedPerakitan = new();

        /// <summary>
        /// POST /Perakitan/PrintRaw — Cetak langsung tanda terima / kwitansi servis via ESC/POS.
        /// Tidak ada dialog browser, tidak ada preview, sekali klik langsung ke printer thermal.
        /// Dilengkapi pencegahan cetak ganda di server (3 detik debounce per ID rakitan).
        /// </summary>
        [HttpPost]
        public async Task<IActionResult> PrintRaw([FromBody] PrintPerakitanRawDto? dto)
        {
            try
            {
                if (dto == null || dto.RakitanId <= 0)
                    return Json(new { success = false, message = "ID perakitan/servis tidak valid." });

                int rakitanId = dto.RakitanId;

                // Cegah cetak ganda di server: 3 detik debounce per ID rakitan
                if (_lastPrintedPerakitan.TryGetValue(rakitanId, out var lastPrintedAt))
                {
                    if ((DateTime.UtcNow - lastPrintedAt).TotalSeconds < 3)
                    {
                        return Json(new { success = true, message = "Kwitansi baru saja dicetak (pencegahan cetak ganda)." });
                    }
                }

                var item = await _assemblyService.GetAssemblyByIdAsync(rakitanId);
                if (item == null)
                    return Json(new { success = false, message = $"Data perakitan/servis ID {rakitanId} tidak ditemukan." });

                var settings = _printerSettingsService.Get();
                var data = _receiptBuilder.BuildPerakitanReceipt(item, settings);
                await _rawPrinterService.SendAsync(data, settings);

                // Tandai waktu sukses cetak
                _lastPrintedPerakitan[rakitanId] = DateTime.UtcNow;

                // Pembersihan berkala jika banyak
                if (_lastPrintedPerakitan.Count > 100)
                {
                    var cutoff = DateTime.UtcNow.AddMinutes(-2);
                    foreach (var key in _lastPrintedPerakitan.Keys)
                    {
                        if (_lastPrintedPerakitan.TryGetValue(key, out var t) && t < cutoff)
                            _lastPrintedPerakitan.TryRemove(key, out _);
                    }
                }

                return Json(new { success = true, message = "Kwitansi servis berhasil dicetak." });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = ex.Message });
            }
        }
    }

    public class PrintPerakitanRawDto
    {
        public int RakitanId { get; set; }
    }

    [Authorize(Roles = "Admin")]
    public class AkuntansiController : Controller
    {
        public IActionResult Index() => RedirectToAction("Index", "Dashboard");
    }

    [Authorize(Roles = "Admin")]
    public class LaporanController : Controller
    {
        private readonly ISalesService _salesService;
        private readonly IInventoryService _inventoryService;
        private readonly IAccountingService _accountingService;

        public LaporanController(ISalesService salesService, IInventoryService inventoryService, IAccountingService accountingService)
        {
            _salesService = salesService;
            _inventoryService = inventoryService;
            _accountingService = accountingService;
        }

        public async Task<IActionResult> Index()
        {
            ViewBag.RecentSales = await _salesService.GetRecentSalesAsync(20);
            ViewBag.LowStock = await _inventoryService.GetLowStockItemsAsync();
            ViewBag.Financial = await _accountingService.GetFinancialReportAsync(DateTime.Today.AddDays(-30), DateTime.Today.AddDays(1));
            return View();
        }

        [HttpGet]
        public async Task<IActionResult> ExportExcel()
        {
            var financial = await _accountingService.GetFinancialReportAsync(DateTime.Today.AddDays(-30), DateTime.Today.AddDays(1));
            var lowStock = await _inventoryService.GetLowStockItemsAsync();
            var recentSales = await _salesService.GetRecentSalesAsync(50);

            var sb = new System.Text.StringBuilder();
            sb.Append('\uFEFF');
            sb.AppendLine("PUSAT LAPORAN ULTIMATE INTEGRATED - GAYA CELL");
            sb.AppendLine($"Tanggal Export: {DateTime.Now:dd/MM/yyyy HH:mm}");
            sb.AppendLine();
            sb.AppendLine("--- RINGKASAN KEUTANGAN & OMSET (30 HARI TERAKHIR) ---");
            sb.AppendLine("Kategori;Nominal (Rp)");
            sb.AppendLine($"Total Omset Penjualan;{financial.PendapatanPenjualan:N0}");
            sb.AppendLine($"Total HPP Penjualan;{financial.HPP:N0}");
            sb.AppendLine($"Laba Bersih Toko;{financial.LabaBersih:N0}");
            sb.AppendLine();

            sb.AppendLine("--- RINGKASAN STOK KRITIS / REORDER NEEDED ---");
            sb.AppendLine("SKU;Nama Barang / Aksesoris;Kategori;Min Stok;Sisa Stok Available");
            foreach (var item in lowStock)
            {
                sb.AppendLine($"\"{item.SKU}\";\"{item.ItemName}\";\"{item.Category}\";{item.MinStock};{item.StockAvailable}");
            }
            sb.AppendLine();

            sb.AppendLine("--- RIWAYAT PENJUALAN TERBARU ---");
            sb.AppendLine("No Nota;Tanggal Transaksi;Metode Pembayaran;Subtotal;Diskon;Total Bayar;Status");
            foreach (var sale in recentSales)
            {
                sb.AppendLine($"\"{sale.NoNota}\";\"{sale.TanggalTransaksi:dd/MM/yyyy HH:mm}\";\"{sale.MetodePembayaran}\";{sale.SubTotal:N0};{sale.Diskon:N0};{sale.Total:N0};\"{sale.Status}\"");
            }

            byte[] bytes = System.Text.Encoding.UTF8.GetBytes(sb.ToString());
            return File(bytes, "text/csv; charset=utf-8", $"Pusat_Laporan_GayaCell_{DateTime.Now:yyyyMMdd_HHmm}.csv");
        }
    }
}
