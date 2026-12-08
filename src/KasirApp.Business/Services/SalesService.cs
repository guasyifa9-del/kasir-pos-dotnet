using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KasirApp.Business.DTOs;
using KasirApp.Common.Exceptions;
using KasirApp.Data.Entities;
using KasirApp.Data.Repositories;

namespace KasirApp.Business.Services
{
    public interface ISalesService
    {
        Task<Sale> CreateSaleAsync(CreateSaleDto dto);
        Task<Sale?> GetSaleByNotaAsync(string noNota);
        Task<IEnumerable<Sale>> GetRecentSalesAsync(int count = 10);
        Task<bool> VoidSaleAsync(int saleId, string reason, int userId);
        Task<Dictionary<int, string>> GetPiutangStatusMapAsync(IEnumerable<int> saleIds);
        Task<(decimal Jumlah, decimal Terbayar, string Status)?> GetPiutangSummaryAsync(int saleId);
    }

    public class SalesService : ISalesService
    {
        private readonly IUnitOfWork _unitOfWork;

        public SalesService(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public async Task<Sale> CreateSaleAsync(CreateSaleDto dto)
        {
            if (dto.Items == null || !dto.Items.Any())
            {
                throw new ValidationException("Keranjang belanja tidak boleh kosong.");
            }

            // Check Customer Credit Limit if PaymentMethod == CustomerCredit
            if (dto.MetodePembayaran == "CustomerCredit")
            {
                if (!dto.CustomerID.HasValue || dto.CustomerID.Value <= 1)
                {
                    throw new ValidationException("Transaksi kredit/utang memerlukan nama pelanggan terdaftar. Silakan pilih nama pelanggan!");
                }

                var customer = await _unitOfWork.Customers.GetByIdAsync(dto.CustomerID.Value);
                if (customer != null)
                {
                    decimal sisaTambahPiutang = dto.Total - dto.Dibayar;
                    if (customer.CreditLimit > 0 && (customer.TotalPiutang + sisaTambahPiutang) > customer.CreditLimit)
                    {
                        throw new ValidationException($"Total transaksi melebihi limit kredit pelanggan (Limit: Rp {customer.CreditLimit:N0}, Piutang saat ini: Rp {customer.TotalPiutang:N0}).");
                    }
                }
            }

            var noNota = $"INV-{DateTime.Now:yyyyMMddHHmmss}-{Random.Shared.Next(1000, 9999)}";

            using var transaction = await _unitOfWork.BeginTransactionAsync();
            try
            {
                var sale = new Sale
                {
                    NoNota = noNota,
                    TanggalTransaksi = DateTime.Now,
                    CustomerID = dto.CustomerID,
                    NamaPelanggan = string.IsNullOrWhiteSpace(dto.NamaPelanggan) ? null : dto.NamaPelanggan.Trim(),
                    SubTotal = dto.SubTotal,
                    Diskon = dto.Diskon,
                    PPN = dto.PPN,
                    Total = dto.Total,
                    Dibayar = dto.Dibayar,
                    Kembali = dto.Kembali,
                    MetodePembayaran = dto.MetodePembayaran,
                    UserID = dto.UserID,
                    Status = "Selesai",
                    Keterangan = dto.Keterangan,
                    CreatedDate = DateTime.Now
                };

                await _unitOfWork.Sales.AddAsync(sale);
                await _unitOfWork.CompleteAsync(); // Save sale to get SaleID

                decimal totalHpp = 0;

                // Process Details & Update Inventory
                foreach (var itemDto in dto.Items)
                {
                    var item = await _unitOfWork.Items.GetByIdAsync(itemDto.ItemID);
                    if (item == null && itemDto.ItemID < 99000)
                    {
                        throw new NotFoundException($"Barang ID {itemDto.ItemID} tidak ditemukan.");
                    }

                    if (item != null)
                    {
                        if (item.Status == "Nonaktif") throw new ValidationException($"Barang '{item.ItemName}' berstatus Nonaktif dan tidak dapat dijual.");
                        totalHpp += (item.PriceBuy * itemDto.Qty);
                    }

                    var detail = new SaleDetail
                    {
                        SaleID = sale.SaleID,
                        ItemID = itemDto.ItemID,
                        Qty = itemDto.Qty,
                        HargaSatuan = itemDto.HargaSatuan,
                        Diskon = itemDto.Diskon,
                        Subtotal = itemDto.Subtotal,
                        Catatan = itemDto.Catatan ?? string.Empty
                    };
                    await _unitOfWork.SaleDetails.AddAsync(detail);

                    // Update Stock (only for registered physical items)
                    if (item != null)
                    {
                        var itemDtoMap = new ItemDto { ItemType = item.ItemType, Category = item.Category };
                        bool isService = !itemDtoMap.IsPhysicalStock;
                        var stocks = await _unitOfWork.Stocks.FindAsync(s => s.ItemID == itemDto.ItemID && s.Warehouse == "Gudang Utama");
                        var stock = stocks.FirstOrDefault();
                        if (!isService)
                        {
                            if (stock == null || stock.QtyAvailable < itemDto.Qty)
                            {
                                int avail = stock?.QtyAvailable ?? 0;
                                throw new InsufficientStockException($"Stok barang '{item.ItemName}' telah habis / tidak mencukupi (Tersedia: {avail}).");
                            }
                        }

                        if (!isService && stock != null)
                        {
                            int qtyBefore = stock.QtyOnHand;
                            stock.QtyOnHand -= itemDto.Qty;
                            stock.QtyAvailable = stock.QtyOnHand - stock.QtyReserved;
                            stock.ModifiedDate = DateTime.Now;
                            _unitOfWork.Stocks.Update(stock);

                            // Stock History Audit
                            var stockHist = new StockHistory
                            {
                                ItemID = itemDto.ItemID,
                                TanggalTransaksi = DateTime.Now,
                                TipeTransaksi = "Out",
                                Qty = itemDto.Qty,
                                QtyBefore = qtyBefore,
                                QtyAfter = stock.QtyOnHand,
                                Keterangan = $"Penjualan Nota #{noNota}",
                                UserID = dto.UserID
                            };
                            await _unitOfWork.StockHistories.AddAsync(stockHist);
                        }
                        else if (isService)
                        {
                            // Auto-queue into Jasa/Service work order queue
                            var srvWorkOrder = new Perakitan
                            {
                                NoRakitan = $"SRV-{noNota.Replace("INV-", "")}-{itemDto.ItemID}",
                                TanggalRakitan = sale.TanggalTransaksi,
                                ItemHasilID = itemDto.ItemID,
                                QtyHasil = itemDto.Qty,
                                BiayaProduksi = itemDto.HargaSatuan,
                                BiayaOverhead = 0,
                                HargaPokok = itemDto.Subtotal,
                                Status = "Diproses",
                                SaleID = sale.SaleID,
                                NamaPelanggan = dto.NamaPelanggan,
                                NoHP = dto.NoHP,
                                EstimasiSelesai = dto.EstimasiSelesai,
                                UserID = dto.UserID,
                                CreatedDate = DateTime.Now
                            };
                            await _unitOfWork.Perakitans.AddAsync(srvWorkOrder);
                        }
                    }
                }

                // Customer Piutang & Loyalty Points Update
                if (dto.CustomerID.HasValue && dto.CustomerID.Value > 0)
                {
                    var customer = await _unitOfWork.Customers.GetByIdAsync(dto.CustomerID.Value);
                    if (customer != null)
                    {
                        bool isCreditMethod = dto.MetodePembayaran == "CustomerCredit" || string.Equals(dto.MetodePembayaran, "Kredit", StringComparison.OrdinalIgnoreCase);
                        decimal sisaPiutang = dto.Total - dto.Dibayar;
                        if (isCreditMethod || (dto.CustomerID.Value > 1 && sisaPiutang > 0))
                        {
                            if (sisaPiutang > 0)
                            {
                                customer.TotalPiutang += sisaPiutang;
                                var hp = new HutangPiutang
                                {
                                    TipeHP = "Piutang",
                                    ReferensiID = sale.SaleID,
                                    CustomerID = customer.CustomerID,
                                    Jumlah = sisaPiutang,
                                    TanggalJatuhTempo = DateTime.Now.AddDays(30),
                                    Terbayar = 0,
                                    Status = "Belum",
                                    JumlahCicilanRencana = dto.JumlahCicilanRencana > 0 ? dto.JumlahCicilanRencana : null,
                                    UserID = dto.UserID,
                                    CreatedDate = DateTime.Now
                                };
                                await _unitOfWork.HutangPiutangs.AddAsync(hp);
                            }
                        }

                        int pointsEarned = (int)(dto.Total / 10000m);
                        customer.LoyaltyPoints += pointsEarned;
                        _unitOfWork.Customers.Update(customer);
                    }
                }

                // Financial Journal Creation
                int debitAkunId = dto.MetodePembayaran switch
                {
                    "QRIS" => 2, // Bank BCA / Akun Bank Digital
                    "BankTransfer" => 2,
                    "CustomerCredit" => 3, // Piutang Usaha
                    _ => 1 // Kas Utama
                };

                var debitJournal = new Jurnal
                {
                    TanggalJurnal = DateTime.Now,
                    AkunID = debitAkunId,
                    Debit = dto.Total,
                    Kredit = 0,
                    Deskripsi = $"Penjualan POS Nota #{noNota}",
                    ReferensiTransaksi = noNota,
                    UserID = dto.UserID
                };

                var creditJournal = new Jurnal
                {
                    TanggalJurnal = DateTime.Now,
                    AkunID = 7,
                    Debit = 0,
                    Kredit = dto.Total,
                    Deskripsi = $"Penjualan POS Nota #{noNota}",
                    ReferensiTransaksi = noNota,
                    UserID = dto.UserID
                };

                await _unitOfWork.Jurnals.AddAsync(debitJournal);
                await _unitOfWork.Jurnals.AddAsync(creditJournal);

                // Update Saldo Akun Finansial (Debit & Kredit)
                var debitAkun = await _unitOfWork.AkunPerkiraans.GetByIdAsync(debitAkunId);
                if (debitAkun != null)
                {
                    UpdateAccountBalance(debitAkun, dto.Total, 0);
                    _unitOfWork.AkunPerkiraans.Update(debitAkun);
                }

                var creditAkun = await _unitOfWork.AkunPerkiraans.GetByIdAsync(7);
                if (creditAkun != null)
                {
                    UpdateAccountBalance(creditAkun, 0, dto.Total);
                    _unitOfWork.AkunPerkiraans.Update(creditAkun);
                }

                // Cost of Goods Sold Journal (HPP)
                if (totalHpp > 0)
                {
                    var hppJournal = new Jurnal
                    {
                        TanggalJurnal = DateTime.Now,
                        AkunID = 8, // HPP
                        Debit = totalHpp,
                        Kredit = 0,
                        Deskripsi = $"HPP Penjualan Nota #{noNota}",
                        ReferensiTransaksi = noNota,
                        UserID = dto.UserID
                    };

                    var persediaanJournal = new Jurnal
                    {
                        TanggalJurnal = DateTime.Now,
                        AkunID = 4, // Persediaan Barang
                        Debit = 0,
                        Kredit = totalHpp,
                        Deskripsi = $"Persediaan Berkurang Nota #{noNota}",
                        ReferensiTransaksi = noNota,
                        UserID = dto.UserID
                    };

                    await _unitOfWork.Jurnals.AddAsync(hppJournal);
                    await _unitOfWork.Jurnals.AddAsync(persediaanJournal);

                    var hppAkun = await _unitOfWork.AkunPerkiraans.GetByIdAsync(8);
                    if (hppAkun != null)
                    {
                        UpdateAccountBalance(hppAkun, totalHpp, 0);
                        _unitOfWork.AkunPerkiraans.Update(hppAkun);
                    }

                    var persediaanAkun = await _unitOfWork.AkunPerkiraans.GetByIdAsync(4);
                    if (persediaanAkun != null)
                    {
                        UpdateAccountBalance(persediaanAkun, 0, totalHpp);
                        _unitOfWork.AkunPerkiraans.Update(persediaanAkun);
                    }
                }

                // Audit Log
                var log = new AuditLog
                {
                    UserID = dto.UserID,
                    Aktivitas = "TRANSAKSI PENJUALAN",
                    Detail = $"Membuat Penjualan #{noNota} Total Rp {dto.Total:N0}",
                    TanggalAktivitas = DateTime.Now
                };
                await _unitOfWork.AuditLogs.AddAsync(log);

                await _unitOfWork.CompleteAsync();
                await transaction.CommitAsync();
                return sale;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<Sale?> GetSaleByNotaAsync(string noNota)
        {
            var sales = await _unitOfWork.Sales.FindAsync(s => s.NoNota == noNota);
            var sale = sales.FirstOrDefault();
            if (sale != null)
            {
                var details = (await _unitOfWork.SaleDetails.FindAsync(d => d.SaleID == sale.SaleID)).ToList();
                var itemIds = details.Select(d => d.ItemID).Distinct().ToList();
                if (itemIds.Any())
                {
                    var items = (await _unitOfWork.Items.FindAsync(i => itemIds.Contains(i.ItemID))).ToDictionary(i => i.ItemID);
                    foreach (var detail in details)
                    {
                        if (items.TryGetValue(detail.ItemID, out var item))
                        {
                            detail.Item = item;
                        }
                    }
                }
                sale.Details = details;

                if (sale.CustomerID.HasValue && sale.CustomerID.Value > 0)
                {
                    sale.Customer = await _unitOfWork.Customers.GetByIdAsync(sale.CustomerID.Value);
                }
                if (sale.UserID > 0)
                {
                    sale.User = await _unitOfWork.Users.GetByIdAsync(sale.UserID);
                }
            }
            return sale;
        }

        public async Task<(decimal Jumlah, decimal Terbayar, string Status)?> GetPiutangSummaryAsync(int saleId)
        {
            var hps = (await _unitOfWork.HutangPiutangs.FindAsync(
                hp => hp.TipeHP == "Piutang" && hp.ReferensiID == saleId)).ToList();
            if (!hps.Any()) return null;

            string status = hps.Any(h => h.Status == "Belum") ? "Belum"
                          : hps.Any(h => h.Status == "Sebagian") ? "Sebagian"
                          : "Lunas";
            return (hps.Sum(h => h.Jumlah), hps.Sum(h => h.Terbayar), status);
        }

        public async Task<Dictionary<int, string>> GetPiutangStatusMapAsync(IEnumerable<int> saleIds)
        {
            var idList = saleIds.ToList();
            var hps = await _unitOfWork.HutangPiutangs.FindAsync(
                hp => hp.TipeHP == "Piutang" && idList.Contains(hp.ReferensiID));

            // Kalau satu SaleID kebetulan punya lebih dari satu baris HutangPiutang,
            // ambil yang paling belum lunas (prioritas: Belum > Sebagian > Lunas)
            return hps
                .GroupBy(hp => hp.ReferensiID)
                .ToDictionary(
                    g => g.Key,
                    g => g.OrderBy(hp =>
                        hp.Status == "Belum" ? 0 :
                        hp.Status == "Sebagian" ? 1 : 2
                    ).First().Status
                );
        }

        public async Task<IEnumerable<Sale>> GetRecentSalesAsync(int count = 10)
        {
            var allSales = await _unitOfWork.Sales.GetAllAsync();
            var sortedSales = allSales.OrderByDescending(s => s.TanggalTransaksi).Take(count).ToList();
            
            // Batch load customers to prevent N+1 queries
            var customerIds = sortedSales
                .Where(s => s.CustomerID.HasValue && s.CustomerID.Value > 0)
                .Select(s => s.CustomerID!.Value)
                .Distinct()
                .ToList();

            if (customerIds.Any())
            {
                var customers = (await _unitOfWork.Customers.FindAsync(c => customerIds.Contains(c.CustomerID)))
                    .ToDictionary(c => c.CustomerID);

                foreach (var s in sortedSales)
                {
                    if (s.CustomerID.HasValue && customers.TryGetValue(s.CustomerID.Value, out var cust))
                    {
                        s.Customer = cust;
                    }
                }
            }

            return sortedSales;
        }

        public async Task<bool> VoidSaleAsync(int saleId, string reason, int userId)
        {
            using var transaction = await _unitOfWork.BeginTransactionAsync();
            try
            {
                var sale = await _unitOfWork.Sales.GetByIdAsync(saleId);
                if (sale == null) throw new NotFoundException("Transaksi penjualan tidak ditemukan.");

                if (sale.Status == "Void") return true;

                sale.Status = "Void";
                sale.Keterangan += $" [VOID: {reason}]";
                _unitOfWork.Sales.Update(sale);

                // Batalkan juga antrian Jasa/Service yang lahir dari transaksi ini —
                // supaya tidak ada pekerjaan "hantu" yang masih kelihatan Diproses/aktif
                // padahal transaksinya sudah dibatalkan.
                var relatedWorkOrders = await _unitOfWork.Perakitans.FindAsync(p => p.SaleID == sale.SaleID);
                foreach (var wo in relatedWorkOrders)
                {
                    wo.Status = "Dibatalkan";
                    _unitOfWork.Perakitans.Update(wo);
                }

                // Restore Stock (only for physical inventory items)
                var details = await _unitOfWork.SaleDetails.FindAsync(d => d.SaleID == sale.SaleID);
                foreach (var detail in details)
                {
                    var item = await _unitOfWork.Items.GetByIdAsync(detail.ItemID);
                    var itemDtoMap = item != null ? new ItemDto { ItemType = item.ItemType, Category = item.Category } : null;
                    bool isService = itemDtoMap != null ? !itemDtoMap.IsPhysicalStock : false;
                    
                    if (!isService)
                    {
                        var stocks = await _unitOfWork.Stocks.FindAsync(s => s.ItemID == detail.ItemID && s.Warehouse == "Gudang Utama");
                        var stock = stocks.FirstOrDefault();
                        if (stock != null)
                        {
                            stock.QtyOnHand += detail.Qty;
                            stock.QtyAvailable = stock.QtyOnHand - stock.QtyReserved;
                            _unitOfWork.Stocks.Update(stock);
                        }
                    }
                }

                // Reverse Customer Piutang if CustomerCredit
                if (sale.MetodePembayaran == "CustomerCredit" && sale.CustomerID.HasValue)
                {
                    var customer = await _unitOfWork.Customers.GetByIdAsync(sale.CustomerID.Value);
                    if (customer != null)
                    {
                        var hps = await _unitOfWork.HutangPiutangs.FindAsync(hp => hp.ReferensiID == sale.SaleID && hp.TipeHP == "Piutang");
                        var hpList = hps.ToList();

                        // Cegah void kalau pelanggan sudah pernah mencicil transaksi ini —
                        // supaya uang yang sudah diterima tidak hilang tak tercatat begitu saja.
                        var totalSudahDicicil = hpList.Sum(h => h.Terbayar);
                        if (totalSudahDicicil > 0)
                        {
                            throw new ValidationException(
                                $"Transaksi ini tidak bisa langsung di-void karena pelanggan sudah pernah membayar cicilan sebesar Rp {totalSudahDicicil:N0}. " +
                                "Tangani dulu pengembalian uang cicilan itu secara manual (refund/catat sebagai lain-lain) sebelum membatalkan transaksi ini.");
                        }

                        // Gunakan sisa piutang yang BENAR-BENAR TERKINI dari HutangPiutang (bukan Total-Dibayar
                        // dari sale, yang bisa sudah tidak akurat kalau ada penyesuaian lain di luar dugaan).
                        decimal sisaPiutangTerkini = hpList.Sum(h => h.Jumlah - h.Terbayar);
                        if (sisaPiutangTerkini > 0)
                        {
                            customer.TotalPiutang -= sisaPiutangTerkini;
                            if (customer.TotalPiutang < 0) customer.TotalPiutang = 0;
                            _unitOfWork.Customers.Update(customer);
                        }

                        foreach (var hp in hpList)
                        {
                            hp.Status = "Lunas"; // Voided
                            _unitOfWork.HutangPiutangs.Update(hp);
                        }
                    }
                }

                // Pembalik Jurnal Akuntansi (Reverse Financial Journals) & Update Saldo Akun
                var relatedJournals = await _unitOfWork.Jurnals.FindAsync(j => j.ReferensiTransaksi == sale.NoNota);
                foreach (var orig in relatedJournals)
                {
                    var reverseJournal = new Jurnal
                    {
                        TanggalJurnal = DateTime.Now,
                        AkunID = orig.AkunID,
                        Debit = orig.Kredit, // Dibalik: Kredit jadi Debit
                        Kredit = orig.Debit, // Dibalik: Debit jadi Kredit
                        Deskripsi = $"[VOID] Pembalik {orig.Deskripsi}",
                        ReferensiTransaksi = $"VOID-{sale.NoNota}",
                        UserID = userId,
                        CreatedDate = DateTime.Now
                    };
                    await _unitOfWork.Jurnals.AddAsync(reverseJournal);

                    var akun = await _unitOfWork.AkunPerkiraans.GetByIdAsync(orig.AkunID);
                    if (akun != null)
                    {
                        UpdateAccountBalance(akun, reverseJournal.Debit, reverseJournal.Kredit);
                        _unitOfWork.AkunPerkiraans.Update(akun);
                    }
                }

                // Audit Log
                await _unitOfWork.AuditLogs.AddAsync(new AuditLog
                {
                    UserID = userId,
                    Aktivitas = "VOID PENJUALAN",
                    Detail = $"Membatalkan Transaksi #{sale.NoNota}. Alasan: {reason}",
                    TanggalAktivitas = DateTime.Now
                });

                await _unitOfWork.CompleteAsync();
                await transaction.CommitAsync();
                return true;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        /// <summary>
        /// Mengupdate saldo akun perkiraan berdasarkan kaidah saldo normal akuntansi:
        /// - Asset & Expense bertambah jika Debit, berkurang jika Kredit
        /// - Liability, Equity, Revenue bertambah jika Kredit, berkurang jika Debit
        /// </summary>
        private static void UpdateAccountBalance(AkunPerkiraan akun, decimal debit, decimal kredit)
        {
            if (akun.TipeAkun == "Asset" || akun.TipeAkun == "Expense")
            {
                akun.Saldo += (debit - kredit);
            }
            else
            {
                akun.Saldo += (kredit - debit);
            }
        }
    }
}
