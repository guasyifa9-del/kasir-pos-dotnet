using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using KasirApp.Business.DTOs;
using KasirApp.Business.Services;
using KasirApp.Common.Exceptions;
using KasirApp.Data.Repositories;
using KasirApp.Web.Services;

namespace KasirApp.Web.Controllers
{
    [Authorize]
    public class KasirController : Controller
    {
        private readonly ISalesService _salesService;
        private readonly IInventoryService _inventoryService;
        private readonly ICustomerService _customerService;
        private readonly IUnitOfWork _unitOfWork;
        private readonly PrinterSettingsService _printerSettingsService;
        private readonly RawPrinterService _rawPrinterService;
        private readonly ReceiptBuilder _receiptBuilder;

        public KasirController(
            ISalesService salesService,
            IInventoryService inventoryService,
            ICustomerService customerService,
            IUnitOfWork unitOfWork,
            PrinterSettingsService printerSettingsService,
            RawPrinterService rawPrinterService,
            ReceiptBuilder receiptBuilder)
        {
            _salesService = salesService;
            _inventoryService = inventoryService;
            _customerService = customerService;
            _unitOfWork = unitOfWork;
            _printerSettingsService = printerSettingsService;
            _rawPrinterService = rawPrinterService;
            _receiptBuilder = receiptBuilder;
        }

        public async Task<IActionResult> Index()
        {
            var items = (await _inventoryService.GetAllItemsAsync(limit: 100000, onlyActive: true)).ToList();
            var categories = items
                .Select(i => i.Category)
                .Where(c => !string.IsNullOrWhiteSpace(c))
                .Distinct()
                .OrderBy(c => c)
                .ToList();

            ViewBag.Categories = categories;
            ViewBag.Customers = await _customerService.GetAllCustomersAsync();
            ViewBag.Items = items;
            return View();
        }

        [HttpGet]
        public async Task<IActionResult> SearchItem(string q)
        {
            IEnumerable<ItemDto> result;
            if (string.IsNullOrWhiteSpace(q))
            {
                result = await _inventoryService.GetAllItemsAsync(limit: 100000, onlyActive: true);
            }
            else
            {
                var itemByCode = await _inventoryService.GetItemByBarcodeOrSkuAsync(q.Trim(), onlyActive: true);
                if (itemByCode != null)
                {
                    result = new[] { itemByCode };
                }
                else
                {
                    result = await _inventoryService.GetAllItemsAsync(q.Trim(), limit: 1000, onlyActive: true);
                }
            }

            var json = System.Text.Json.JsonSerializer.Serialize(result);
            return Content(json, "application/json");
        }

        [HttpPost]
        public async Task<IActionResult> Checkout([FromBody] CreateSaleDto dto)
        {
            try
            {
                var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                int userId = int.TryParse(userIdClaim, out int uid) ? uid : 1;

                dto.UserID = userId;
                var sale = await _salesService.CreateSaleAsync(dto);

                return Json(new
                {
                    success = true,
                    message = "Transaksi penjualan berhasil disimpan!",
                    noNota = sale.NoNota,
                    total = sale.Total,
                    saleId = sale.SaleID
                });
            }
            catch (ValidationException ex)
            {
                return Json(new { success = false, message = ex.Message });
            }
            catch (InsufficientStockException ex)
            {
                return Json(new { success = false, message = ex.Message });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Gagal memproses transaksi: " + ex.Message });
            }
        }

        [HttpPost]
        public async Task<IActionResult> CreateQuickService([FromBody] QuickServiceDto dto)
        {
            try
            {
                if (dto == null || string.IsNullOrWhiteSpace(dto.Name))
                {
                    var errJson = System.Text.Json.JsonSerializer.Serialize(new { success = false, message = "Nama Jasa / Service wajib diisi!" });
                    return Content(errJson, "application/json");
                }
                if (dto.Price <= 0)
                {
                    var errJson = System.Text.Json.JsonSerializer.Serialize(new { success = false, message = "Harga / Biaya Jasa wajib diisi lebih dari 0!" });
                    return Content(errJson, "application/json");
                }

                string name = dto.Name.Trim();
                var allItems = await _inventoryService.GetAllItemsAsync(limit: 100000, onlyActive: true);
                var existing = allItems.FirstOrDefault(i => string.Equals(i.ItemName, name, StringComparison.OrdinalIgnoreCase) && i.IsJasaOrRakitan);

                if (existing != null)
                {
                    if (existing.PriceSell != dto.Price)
                    {
                        existing.PriceSell = dto.Price;
                        await _inventoryService.UpdateItemAsync(existing);
                    }
                    var successJson = System.Text.Json.JsonSerializer.Serialize(new { success = true, item = existing });
                    return Content(successJson, "application/json");
                }

                var newItemDto = new ItemDto
                {
                    SKU = $"JSA-{DateTime.Now:yyyyMMddHHmmss}-{Random.Shared.Next(1000, 9999)}",
                    ItemName = name,
                    Category = "Jasa / Service",
                    Brand = "Service Toko",
                    PriceBuy = 0,
                    PriceSell = dto.Price,
                    MinStock = 0,
                    StockAvailable = 9999,
                    Barcode = "",
                    ItemType = "Jasa",
                    Status = "Aktif"
                };

                var createdItem = await _inventoryService.CreateItemAsync(newItemDto);
                var createdJson = System.Text.Json.JsonSerializer.Serialize(new { success = true, item = createdItem });
                return Content(createdJson, "application/json");
            }
            catch (Exception ex)
            {
                var catErrJson = System.Text.Json.JsonSerializer.Serialize(new { success = false, message = "Gagal membuat item Jasa: " + ex.Message });
                return Content(catErrJson, "application/json");
            }
        }

        [HttpGet]
        public async Task<IActionResult> Struk(string noNota)
        {
            var sale = await _salesService.GetSaleByNotaAsync(noNota);
            if (sale == null) return NotFound("Struk nota tidak ditemukan.");
            return PartialView("_StrukPartial", sale);
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, DateTime> _lastPrintedReceipts = new();

        /// <summary>
        /// POST /Kasir/PrintRaw — Cetak langsung struk penjualan via ESC/POS.
        /// Tidak ada dialog browser, tidak ada preview, sekali klik langsung ke printer.
        /// Dilengkapi pencegahan cetak ganda di server (3 detik debounce per nomor nota).
        /// </summary>
        [HttpPost]
        public async Task<IActionResult> PrintRaw([FromBody] PrintRawDto? dto)
        {
            try
            {
                var nota = dto?.NoNota;
                if (string.IsNullOrWhiteSpace(nota))
                    return Json(new { success = false, message = "Nomor nota tidak valid." });

                var notaKey = nota.Trim();

                // Cegah cetak ganda di server: abaikan permintaan jika nota yang sama baru saja sukses dicetak dalam 3 detik
                if (_lastPrintedReceipts.TryGetValue(notaKey, out var lastPrintedAt))
                {
                    if ((DateTime.UtcNow - lastPrintedAt).TotalSeconds < 3)
                    {
                        return Json(new { success = true, message = "Struk baru saja dicetak (pencegahan cetak ganda)." });
                    }
                }

                var sale = await _salesService.GetSaleByNotaAsync(notaKey);
                if (sale == null)
                    return Json(new { success = false, message = $"Struk nota '{notaKey}' tidak ditemukan." });

                var settings = _printerSettingsService.Get();
                var data = _receiptBuilder.BuildSaleReceipt(sale, settings, _unitOfWork);
                await _rawPrinterService.SendAsync(data, settings);

                // Tandai waktu sukses cetak untuk nota ini
                _lastPrintedReceipts[notaKey] = DateTime.UtcNow;

                // Pembersihan memori berkala untuk nota-nota lama (> 2 menit)
                if (_lastPrintedReceipts.Count > 100)
                {
                    var cutoff = DateTime.UtcNow.AddMinutes(-2);
                    foreach (var key in _lastPrintedReceipts.Keys)
                    {
                        if (_lastPrintedReceipts.TryGetValue(key, out var t) && t < cutoff)
                            _lastPrintedReceipts.TryRemove(key, out _);
                    }
                }

                return Json(new { success = true, message = "Struk berhasil dicetak." });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = ex.Message });
            }
        }
    }

    public class PrintRawDto
    {
        public string? NoNota { get; set; }
    }
}
