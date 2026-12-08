using System.Security.Claims;
using System.Text.Json;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using KasirApp.Business.DTOs;
using KasirApp.Business.Services;
using KasirApp.Data.Entities;
using KasirApp.Data.Repositories;
using KasirApp.Web.Services;

namespace KasirApp.Web.Controllers
{
    [Authorize]
    public class CustomerController : Controller
    {
        private readonly ICustomerService _customerService;
        private readonly IUnitOfWork _unitOfWork;
        private readonly RawPrinterService _rawPrinterService;
        private readonly PrinterSettingsService _printerSettingsService;
        private readonly ReceiptBuilder _receiptBuilder;

        public CustomerController(
            ICustomerService customerService,
            IUnitOfWork unitOfWork,
            RawPrinterService rawPrinterService,
            PrinterSettingsService printerSettingsService,
            ReceiptBuilder receiptBuilder)
        {
            _customerService = customerService;
            _unitOfWork = unitOfWork;
            _rawPrinterService = rawPrinterService;
            _printerSettingsService = printerSettingsService;
            _receiptBuilder = receiptBuilder;
        }

        public async Task<IActionResult> Index()
        {
            var customers = (await _unitOfWork.Customers.GetAllAsync())
                .OrderBy(c => c.CustomerName)
                .ToList();

            var piutangList = (await _unitOfWork.HutangPiutangs.FindAsync(hp => hp.TipeHP == "Piutang")).ToList();
            var sales = (await _unitOfWork.Sales.GetAllAsync()).ToDictionary(s => s.SaleID, s => s.NoNota);
            var historyLogs = (await _unitOfWork.CicilanPembayarans.GetAllAsync())
                .OrderByDescending(c => c.TanggalBayar)
                .ToList();

            ViewBag.Customers = customers;
            ViewBag.PiutangList = piutangList;
            ViewBag.SalesMap = sales;
            ViewBag.HistoryLogs = historyLogs;

            return View(customers);
        }

        [HttpPost]
        public async Task<IActionResult> CreateQuickCustomer([FromBody] QuickCustomerDto dto)
        {
            try
            {
                if (dto == null || string.IsNullOrWhiteSpace(dto.Name))
                {
                    var errJson = JsonSerializer.Serialize(new { success = false, message = "Nama pelanggan wajib diisi!" });
                    return Content(errJson, "application/json");
                }

                string name = dto.Name.Trim();
                string phone = (dto.Phone ?? "").Trim();

                var nameLower = name.ToLower();
                var existing = (await _unitOfWork.Customers.FindAsync(c => c.CustomerName.ToLower() == nameLower)).FirstOrDefault();
                if (existing != null)
                {
                    if (!string.IsNullOrEmpty(phone) && string.IsNullOrEmpty(existing.Phone))
                    {
                        existing.Phone = phone;
                        _unitOfWork.Customers.Update(existing);
                        await _unitOfWork.CompleteAsync();
                    }
                    var existJson = JsonSerializer.Serialize(new { success = true, customer = existing });
                    return Content(existJson, "application/json");
                }

                var newCust = new Customer
                {
                    CustomerName = name,
                    Phone = phone,
                    CustomerType = string.IsNullOrWhiteSpace(dto.CustomerType) ? "Retail" : dto.CustomerType,
                    Group = "Reguler",
                    CreditLimit = User.IsInRole("Admin") && dto.CreditLimit > 0 ? dto.CreditLimit : 0,
                    TotalPiutang = 0,
                    LoyaltyPoints = 0,
                    Status = "Aktif",
                    CreatedDate = DateTime.Now
                };

                await _unitOfWork.Customers.AddAsync(newCust);
                await _unitOfWork.CompleteAsync();

                var successJson = JsonSerializer.Serialize(new { success = true, customer = newCust });
                return Content(successJson, "application/json");
            }
            catch (Exception ex)
            {
                var catErrJson = JsonSerializer.Serialize(new { success = false, message = "Gagal membuat pelanggan baru: " + ex.Message });
                return Content(catErrJson, "application/json");
            }
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> UpdateCreditLimit([FromBody] UpdateCreditLimitDto dto)
        {
            try
            {
                if (dto == null || dto.CustomerID <= 0)
                    return Content(JsonSerializer.Serialize(new { success = false, message = "Data pelanggan tidak valid." }), "application/json");
                if (dto.CreditLimit < 0)
                    return Content(JsonSerializer.Serialize(new { success = false, message = "Limit kredit tidak boleh negatif." }), "application/json");

                var cust = await _unitOfWork.Customers.GetByIdAsync(dto.CustomerID);
                if (cust == null)
                    return Content(JsonSerializer.Serialize(new { success = false, message = "Pelanggan tidak ditemukan." }), "application/json");

                cust.CreditLimit = dto.CreditLimit;
                _unitOfWork.Customers.Update(cust);
                await _unitOfWork.CompleteAsync();

                return Content(JsonSerializer.Serialize(new { success = true, creditLimit = cust.CreditLimit }), "application/json");
            }
            catch (Exception ex)
            {
                return Content(JsonSerializer.Serialize(new { success = false, message = "Gagal menyimpan limit kredit: " + ex.Message }), "application/json");
            }
        }

        [HttpPost]
        public async Task<IActionResult> PayInstallment([FromBody] PayInstallmentDto dto)
        {
            if (dto == null || dto.HPID <= 0 || dto.AmountPaid <= 0)
            {
                var valErrJson = JsonSerializer.Serialize(new { success = false, message = "Jumlah pembayaran cicilan tidak valid!" });
                return Content(valErrJson, "application/json");
            }

            using var transaction = await _unitOfWork.BeginTransactionAsync();
            try
            {
                var hp = await _unitOfWork.HutangPiutangs.GetByIdAsync(dto.HPID);
                if (hp == null)
                {
                    var notFoundJson = JsonSerializer.Serialize(new { success = false, message = "Record piutang tidak ditemukan!" });
                    return Content(notFoundJson, "application/json");
                }

                var userIdClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                int userId = int.TryParse(userIdClaim, out int uid) ? uid : 1;

                hp.Terbayar += dto.AmountPaid;
                decimal sisaSetelah = Math.Max(0, hp.Jumlah - hp.Terbayar);

                if (sisaSetelah <= 0)
                {
                    hp.Status = "Lunas";
                }
                else
                {
                    hp.Status = "Sebagian";
                }

                _unitOfWork.HutangPiutangs.Update(hp);

                var cicilanLog = new CicilanPembayaran
                {
                    HPID = hp.HPID,
                    TanggalBayar = DateTime.Now,
                    JumlahDibayar = dto.AmountPaid,
                    SisaSetelahBayar = sisaSetelah,
                    MetodePembayaran = string.IsNullOrWhiteSpace(dto.PaymentMethod) ? "Cash" : dto.PaymentMethod,
                    Catatan = dto.Catatan ?? "",
                    UserID = userId,
                    CreatedDate = DateTime.Now
                };

                await _unitOfWork.CicilanPembayarans.AddAsync(cicilanLog);

                string custName = "Pelanggan";
                if (hp.CustomerID.HasValue && hp.CustomerID.Value > 0)
                {
                    var cust = await _unitOfWork.Customers.GetByIdAsync(hp.CustomerID.Value);
                    if (cust != null)
                    {
                        custName = cust.CustomerName;
                        cust.TotalPiutang = Math.Max(0, cust.TotalPiutang - dto.AmountPaid);
                        _unitOfWork.Customers.Update(cust);
                    }
                }

                // Catat Jurnal Akuntansi & Update Saldo Akun
                var paymentMethod = string.IsNullOrWhiteSpace(dto.PaymentMethod) ? "Cash" : dto.PaymentMethod;
                int akunKasBankId = (paymentMethod == "BankTransfer" || paymentMethod == "QRIS" || paymentMethod == "Transfer" || paymentMethod == "DebitCard") ? 2 : 1;
                var now = DateTime.Now;
                var refNo = $"CICIL-{hp.HPID}-{now:yyyyMMddHHmmss}";

                await _unitOfWork.Jurnals.AddAsync(new Jurnal
                {
                    TanggalJurnal = now,
                    AkunID = akunKasBankId,
                    Debit = dto.AmountPaid,
                    Kredit = 0,
                    Deskripsi = $"Penerimaan Cicilan Piutang #{hp.HPID} ({custName})",
                    ReferensiTransaksi = refNo,
                    UserID = userId
                });

                await _unitOfWork.Jurnals.AddAsync(new Jurnal
                {
                    TanggalJurnal = now,
                    AkunID = 3, // 1100 - Piutang Usaha
                    Debit = 0,
                    Kredit = dto.AmountPaid,
                    Deskripsi = $"Pengurangan Piutang Cicilan #{hp.HPID} ({custName})",
                    ReferensiTransaksi = refNo,
                    UserID = userId
                });

                // Update Saldo Akun Finansial: Kas/Bank bertambah, Piutang berkurang
                var kasBankAkun = await _unitOfWork.AkunPerkiraans.GetByIdAsync(akunKasBankId);
                if (kasBankAkun != null)
                {
                    kasBankAkun.Saldo += dto.AmountPaid;
                    _unitOfWork.AkunPerkiraans.Update(kasBankAkun);
                }

                var piutangAkun = await _unitOfWork.AkunPerkiraans.GetByIdAsync(3);
                if (piutangAkun != null)
                {
                    piutangAkun.Saldo -= dto.AmountPaid;
                    _unitOfWork.AkunPerkiraans.Update(piutangAkun);
                }

                await _unitOfWork.CompleteAsync();
                await transaction.CommitAsync();

                var payJson = JsonSerializer.Serialize(new
                {
                    success = true,
                    cicilanId = cicilanLog.CicilanID,
                    hpId = hp.HPID,
                    terbayar = hp.Terbayar,
                    sisa = sisaSetelah,
                    status = hp.Status,
                    message = sisaSetelah <= 0 ? "Cicilan lunas! Status berhasil diubah menjadi Lunas." : "Pembayaran cicilan berhasil dicatat."
                });
                return Content(payJson, "application/json");
            }
            catch (Exception ex)
            {
                await transaction.RollbackAsync();
                var payErrJson = JsonSerializer.Serialize(new { success = false, message = "Gagal memproses pembayaran cicilan: " + ex.Message });
                return Content(payErrJson, "application/json");
            }
        }

        [HttpGet]
        public async Task<IActionResult> KwitansiCicilan(int id)
        {
            var cicilan = await _unitOfWork.CicilanPembayarans.GetByIdAsync(id);
            if (cicilan == null) return NotFound("Data cicilan tidak ditemukan.");

            var hp = await _unitOfWork.HutangPiutangs.GetByIdAsync(cicilan.HPID);
            if (hp != null) cicilan.HutangPiutang = hp;

            Customer? cust = null;
            if (hp?.CustomerID != null && hp.CustomerID.Value > 0)
            {
                cust = await _unitOfWork.Customers.GetByIdAsync(hp.CustomerID.Value);
            }

            Sale? sale = null;
            if (hp != null && hp.ReferensiID > 0)
            {
                sale = await _unitOfWork.Sales.GetByIdAsync(hp.ReferensiID);
            }

            ViewBag.Customer = cust;
            ViewBag.Sale = sale;

            return PartialView("_KwitansiCicilanPartial", cicilan);
        }

        private static readonly System.Collections.Concurrent.ConcurrentDictionary<int, DateTime> _lastPrintedCicilan = new();

        /// <summary>
        /// POST /Customer/PrintRaw — Cetak langsung kwitansi cicilan via ESC/POS.
        /// Tidak ada dialog browser, tidak ada preview, sekali klik langsung ke printer thermal.
        /// Dilengkapi pencegahan cetak ganda di server (3 detik debounce per ID cicilan).
        /// </summary>
        [HttpPost]
        public async Task<IActionResult> PrintRaw([FromBody] PrintCicilanRawDto? dto)
        {
            try
            {
                if (dto == null || dto.CicilanId <= 0)
                    return Json(new { success = false, message = "ID cicilan tidak valid." });

                int cicilanId = dto.CicilanId;

                // Cegah cetak ganda di server: 3 detik debounce per ID cicilan
                if (_lastPrintedCicilan.TryGetValue(cicilanId, out var lastPrintedAt))
                {
                    if ((DateTime.UtcNow - lastPrintedAt).TotalSeconds < 3)
                    {
                        return Json(new { success = true, message = "Kwitansi baru saja dicetak (pencegahan cetak ganda)." });
                    }
                }

                var cicilan = await _unitOfWork.CicilanPembayarans.GetByIdAsync(cicilanId);
                if (cicilan == null)
                    return Json(new { success = false, message = $"Data cicilan ID {cicilanId} tidak ditemukan." });

                var hp = await _unitOfWork.HutangPiutangs.GetByIdAsync(cicilan.HPID);
                if (hp != null) cicilan.HutangPiutang = hp;

                Customer? cust = null;
                if (hp?.CustomerID != null && hp.CustomerID.Value > 0)
                {
                    cust = await _unitOfWork.Customers.GetByIdAsync(hp.CustomerID.Value);
                }

                Sale? sale = null;
                if (hp != null && hp.ReferensiID > 0)
                {
                    sale = await _unitOfWork.Sales.GetByIdAsync(hp.ReferensiID);
                }

                var settings = _printerSettingsService.Get();
                var data = _receiptBuilder.BuildCicilanReceipt(cicilan, cust, sale, settings);
                await _rawPrinterService.SendAsync(data, settings);

                // Tandai waktu sukses cetak
                _lastPrintedCicilan[cicilanId] = DateTime.UtcNow;

                // Pembersihan berkala jika banyak
                if (_lastPrintedCicilan.Count > 100)
                {
                    var cutoff = DateTime.UtcNow.AddMinutes(-2);
                    foreach (var key in _lastPrintedCicilan.Keys)
                    {
                        if (_lastPrintedCicilan.TryGetValue(key, out var t) && t < cutoff)
                            _lastPrintedCicilan.TryRemove(key, out _);
                    }
                }

                return Json(new { success = true, message = "Kwitansi cicilan berhasil dicetak." });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = ex.Message });
            }
        }
    }

    public class PrintCicilanRawDto
    {
        public int CicilanId { get; set; }
    }
}
