using System.Linq;
using System.Security.Claims;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using KasirApp.Business.DTOs;
using KasirApp.Business.Services;
using KasirApp.Data.Entities;

namespace KasirApp.Web.Controllers
{
    [Authorize(Roles = "Admin")]
    public class ItemController : Controller
    {
        private readonly IInventoryService _inventoryService;
        private readonly ISupplierService _supplierService;
        private readonly IWebHostEnvironment _env;

        public ItemController(IInventoryService inventoryService, ISupplierService supplierService, IWebHostEnvironment env)
        {
            _inventoryService = inventoryService;
            _supplierService = supplierService;
            _env = env;
        }

        public async Task<IActionResult> Index(string? q, string? category, int? supplierId, string? stockStatus)
        {
            ViewBag.CurrentCategory = category ?? "Semua";
            ViewBag.CurrentSupplierId = supplierId;
            ViewBag.CurrentStockStatus = stockStatus ?? "Semua";
            ViewBag.SearchQuery = q;

            // Fetch all items (including Jasa/Service so they can be viewed, searched, and managed in Inventaris)
            var allItems = (await _inventoryService.GetAllItemsAsync(limit: 100000)).ToList();

            var categories = allItems.Select(i => i.Category).Where(c => !string.IsNullOrWhiteSpace(c)).Distinct().OrderBy(c => c).ToList();
            var brands = allItems.Select(i => i.Brand).Where(b => !string.IsNullOrWhiteSpace(b)).Distinct().OrderBy(b => b).ToList();

            ViewBag.Categories = categories;
            ViewBag.Brands = brands;
            ViewBag.Suppliers = await _supplierService.GetAllSuppliersAsync();

            var filteredItems = allItems.AsEnumerable();

            if (!string.IsNullOrEmpty(q))
            {
                var queryLower = q.Trim().ToLower();
                var queryWords = queryLower.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                filteredItems = filteredItems.Where(i =>
                    queryWords.All(w =>
                        (i.ItemName != null && i.ItemName.ToLower().Contains(w)) ||
                        (i.SKU != null && i.SKU.ToLower().Contains(w)) ||
                        (i.Barcode != null && i.Barcode.Contains(w)) ||
                        (i.Brand != null && i.Brand.ToLower().Contains(w)) ||
                        (i.Category != null && i.Category.ToLower().Contains(w))
                    )
                );
            }

            if (!string.IsNullOrEmpty(category) && category != "Semua")
            {
                filteredItems = filteredItems.Where(i => i.Category.Equals(category, StringComparison.OrdinalIgnoreCase));
            }

            if (!string.IsNullOrEmpty(stockStatus) && stockStatus != "Semua")
            {
                if (stockStatus.Equals("Habis", StringComparison.OrdinalIgnoreCase))
                {
                    filteredItems = filteredItems.Where(i => i.IsPhysicalStock && i.StockAvailable <= 0);
                }
                else if (stockStatus.Equals("Kritis", StringComparison.OrdinalIgnoreCase) || stockStatus.Equals("Menipis", StringComparison.OrdinalIgnoreCase))
                {
                    filteredItems = filteredItems.Where(i => i.IsPhysicalStock && i.StockAvailable <= i.MinStock);
                }
                else if (stockStatus.Equals("Sehat", StringComparison.OrdinalIgnoreCase))
                {
                    filteredItems = filteredItems.Where(i => i.IsPhysicalStock && i.StockAvailable > i.MinStock);
                }
                else if (stockStatus.Equals("Jasa", StringComparison.OrdinalIgnoreCase))
                {
                    filteredItems = filteredItems.Where(i => !i.IsPhysicalStock);
                }
            }

            return View(filteredItems.ToList());
        }

        [HttpPost]
        public async Task<IActionResult> Create(ItemDto dto, IFormFile? photoFile)
        {
            try
            {
                if (photoFile != null && photoFile.Length > 0)
                {
                    string photoPath = await SaveProductFileAsync(photoFile);
                    dto.PhotoPath = photoPath;
                }

                await _inventoryService.CreateItemAsync(dto);
                TempData["Success"] = "Barang aksesoris baru berhasil ditambahkan.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Gagal menambahkan item: " + ex.Message;
            }
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        public async Task<IActionResult> Update(ItemDto dto, IFormFile? photoFile)
        {
            try
            {
                if (photoFile != null && photoFile.Length > 0)
                {
                    string photoPath = await SaveProductFileAsync(photoFile);
                    dto.PhotoPath = photoPath;
                }

                await _inventoryService.UpdateItemAsync(dto);
                TempData["Success"] = "Data barang berhasil diperbarui.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Gagal memperbarui item: " + ex.Message;
            }
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        public async Task<IActionResult> Delete(int id)
        {
            await _inventoryService.DeleteItemAsync(id);
            TempData["Success"] = "Data barang berhasil dihapus.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        public async Task<IActionResult> StockOpname(StockOpnameDto dto)
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            dto.UserID = int.TryParse(userIdClaim, out int uid) ? uid : 1;

            await _inventoryService.ProcessStockOpnameAsync(dto);
            TempData["Success"] = "Stok opname berhasil direkonsiliasi.";
            return RedirectToAction(nameof(Index));
        }

        [HttpPost]
        public async Task<IActionResult> ImportCsv(IFormFile csvFile)
        {
            if (csvFile == null || csvFile.Length == 0)
            {
                TempData["Error"] = "Pilih file CSV / Excel untuk di-import.";
                return RedirectToAction(nameof(Index));
            }

            try
            {
                using var stream = csvFile.OpenReadStream();
                int count = await _inventoryService.ImportItemsFromCsvAsync(stream);
                TempData["Success"] = $"Berhasil meng-import {count} barang aksesoris secara massal!";
            }
            catch (Exception ex)
            {
                TempData["Error"] = "Gagal meng-import data: " + ex.Message;
            }

            return RedirectToAction(nameof(Index));
        }

        [HttpGet]
        public async Task<IActionResult> ExportCsv(string? q, string? category)
        {
            var items = await _inventoryService.GetAllItemsAsync(q, category, limit: 100000);
            var sb = new StringBuilder();
            sb.AppendLine("SKU,Barcode,NamaBarang,Kategori,Brand,HargaJual,StokTersedia,MinStok,Status");
            foreach (var item in items)
            {
                sb.AppendLine($"\"{item.SKU}\",\"{item.Barcode}\",\"{item.ItemName?.Replace("\"", "\"\"")}\",\"{item.Category}\",\"{item.Brand}\",{item.PriceSell},{item.StockAvailable},{item.MinStock},\"{item.Status}\"");
            }
            var bytes = Encoding.UTF8.GetBytes(sb.ToString());
            return File(bytes, "text/csv", $"Data_Stok_Barang_GayaCell_{DateTime.Now:yyyyMMdd_HHmm}.csv");
        }

        [HttpGet]
        public IActionResult DownloadTemplate()
        {
            var csv = "SKU,Barcode,NamaBarang,Kategori,Brand,HargaJual,StokTersedia,MinStok,Status\n" +
                      "ACC-HP-101,8991001101,Charger GaN 65W,Aksesoris HP,Anker,150000,20,5,Aktif\n" +
                      "ACC-PC-102,8992002102,SSD NVMe 1TB,Komputer,Samsung,1250000,15,3,Aktif\n";

            var bytes = Encoding.UTF8.GetBytes(csv);
            return File(bytes, "text/csv", "Template_Import_Barang_KasirApp.csv");
        }

        private async Task<string> SaveProductFileAsync(IFormFile file)
        {
            string uploadsFolder = Path.Combine(_env.WebRootPath, "uploads", "products");
            if (!Directory.Exists(uploadsFolder))
            {
                Directory.CreateDirectory(uploadsFolder);
            }

            string uniqueFileName = Guid.NewGuid().ToString("N") + "_" + Path.GetFileName(file.FileName);
            string filePath = Path.Combine(uploadsFolder, uniqueFileName);

            using (var fileStream = new FileStream(filePath, FileMode.Create))
            {
                await file.CopyToAsync(fileStream);
            }

            return "/uploads/products/" + uniqueFileName;
        }
    }

    [Authorize]
    public class PenjualanController : Controller
    {
        private readonly ISalesService _salesService;

        public PenjualanController(ISalesService salesService)
        {
            _salesService = salesService;
        }

        public async Task<IActionResult> Index()
        {
            var sales = await _salesService.GetRecentSalesAsync(50);
            var salesList = sales.ToList();
            ViewBag.PiutangStatus = await _salesService.GetPiutangStatusMapAsync(salesList.Select(s => s.SaleID));
            return View(salesList);
        }

        public async Task<IActionResult> Detail(string noNota)
        {
            var sale = await _salesService.GetSaleByNotaAsync(noNota);
            if (sale == null) return NotFound();

            var ps = await _salesService.GetPiutangSummaryAsync(sale.SaleID);
            if (ps.HasValue)
            {
                ViewBag.PiutangJumlah = ps.Value.Jumlah;
                ViewBag.PiutangTerbayar = ps.Value.Terbayar;
                ViewBag.PiutangStatus = ps.Value.Status;
            }
            return View(sale);
        }

        [HttpPost]
        public async Task<IActionResult> Void(int saleId, string reason)
        {
            var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
            int userId = int.TryParse(userIdClaim, out int uid) ? uid : 1;

            try
            {
                await _salesService.VoidSaleAsync(saleId, reason, userId);
                TempData["Success"] = "Transaksi berhasil dibatalkan (Void).";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }
            return RedirectToAction(nameof(Index));
        }
    }

    [Authorize]
    public class PelangganController : Controller
    {
        public IActionResult Index() => RedirectToAction("Index", "Customer");
        [HttpPost] public IActionResult Create() => RedirectToAction("Index", "Customer");
        [HttpPost] public IActionResult Update() => RedirectToAction("Index", "Customer");
        [HttpPost] public IActionResult PayCredit() => RedirectToAction("Index", "Customer");
        [HttpPost] public IActionResult Delete() => RedirectToAction("Index", "Customer");
    }

    [Authorize(Roles = "Admin")]
    public class SupplierController : Controller
    {
        public IActionResult Index() => RedirectToAction("Index", "Dashboard");
    }
}
