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
    public interface IAssemblyService
    {
        Task<Perakitan> CreateAssemblyAsync(CreateAssemblyDto dto);
        Task<IEnumerable<Perakitan>> GetAssemblyListAsync();
        Task<Perakitan?> GetAssemblyByIdAsync(int id);
        Task<bool> DeleteAssemblyAsync(int id);
        Task<int> DeleteBatchAssemblyAsync(IEnumerable<int> ids);
    }

    public class AssemblyService : IAssemblyService
    {
        private readonly IUnitOfWork _unitOfWork;
        public AssemblyService(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

        public async Task<Perakitan> CreateAssemblyAsync(CreateAssemblyDto dto)
        {
            if (dto == null) throw new ValidationException("Data perakitan tidak boleh kosong.");
            if (dto.QtyHasil <= 0) dto.QtyHasil = 1;

            if (dto.Components == null) dto.Components = new List<AssemblyComponentDto>();

            // Deduplicate components
            var aggregatedComponents = dto.Components
                .Where(c => c.ItemBahanID > 0 && c.QtyBahan > 0)
                .GroupBy(c => c.ItemBahanID)
                .Select(g => new AssemblyComponentDto
                {
                    ItemBahanID = g.Key,
                    QtyBahan = g.Sum(x => x.QtyBahan)
                }).ToList();

            using var transaction = await _unitOfWork.BeginTransactionAsync();
            try
            {
                Item? itemHasil = null;
                if (dto.ItemHasilID > 0)
                {
                    itemHasil = await _unitOfWork.Items.GetByIdAsync(dto.ItemHasilID);
                }

                if (itemHasil == null && !string.IsNullOrWhiteSpace(dto.CustomItemHasilName))
                {
                    string customName = dto.CustomItemHasilName.Trim();
                    var existingItems = await _unitOfWork.Items.FindAsync(i => i.ItemName.ToLower() == customName.ToLower());
                    itemHasil = existingItems.FirstOrDefault();

                    if (itemHasil == null)
                    {
                        itemHasil = new Item
                        {
                            SKU = $"JSA-{DateTime.Now:yyyyMMdd}-{new Random().Next(100, 999)}",
                            ItemName = customName,
                            Description = string.Empty,
                            Category = "Jasa / Service",
                            Brand = "Custom",
                            ItemType = "Jasa",
                            PriceBuy = 0,
                            PriceSell = (dto.BiayaProduksi + dto.BiayaOverhead),
                            MinStock = 0,
                            Status = "Aktif",
                            CreatedDate = DateTime.Now
                        };
                        await _unitOfWork.Items.AddAsync(itemHasil);
                        await _unitOfWork.CompleteAsync();
                    }
                    dto.ItemHasilID = itemHasil.ItemID;
                }

                if (itemHasil == null) throw new NotFoundException("Produk/Jasa hasil tidak ditemukan / nama tidak valid.");

                decimal totalBiayaBahan = 0;
                foreach (var comp in aggregatedComponents)
                {
                    var bahan = await _unitOfWork.Items.GetByIdAsync(comp.ItemBahanID);
                    if (bahan != null)
                    {
                        totalBiayaBahan += (bahan.PriceBuy * comp.QtyBahan);
                    }
                }

                decimal hargaBahanFinal = dto.BiayaProduksi > 0 ? dto.BiayaProduksi : totalBiayaBahan;
                decimal totalHargaPokok = hargaBahanFinal + dto.BiayaOverhead;

                if (itemHasil.PriceSell == 0) itemHasil.PriceSell = totalHargaPokok;
                _unitOfWork.Items.Update(itemHasil);

                var noRakitan = $"SRV-{DateTime.Now:yyyyMMddHHmmss}";
                var perakitan = new Perakitan
                {
                    NoRakitan = noRakitan,
                    TanggalRakitan = DateTime.Now,
                    ItemHasilID = dto.ItemHasilID,
                    QtyHasil = dto.QtyHasil,
                    BiayaProduksi = hargaBahanFinal,
                    BiayaOverhead = dto.BiayaOverhead,
                    HargaPokok = totalHargaPokok,
                    Status = "Diproses",
                    UserID = dto.UserID,
                    CreatedDate = DateTime.Now
                };

                await _unitOfWork.Perakitans.AddAsync(perakitan);

                foreach (var comp in aggregatedComponents)
                {
                    await _unitOfWork.DetailPerakitans.AddAsync(new DetailPerakitan
                    {
                        Perakitan = perakitan,
                        ItemBahanID = comp.ItemBahanID,
                        QtyBahan = comp.QtyBahan
                    });
                }

                await _unitOfWork.CompleteAsync();
                await transaction.CommitAsync();
                return perakitan;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<IEnumerable<Perakitan>> GetAssemblyListAsync()
        {
            var list = (await _unitOfWork.Perakitans.GetAllAsync()).ToList();
            var itemIds = list.Select(p => p.ItemHasilID).Distinct().ToList();
            if (itemIds.Any())
            {
                var items = (await _unitOfWork.Items.FindAsync(i => itemIds.Contains(i.ItemID))).ToDictionary(i => i.ItemID);
                foreach (var p in list)
                {
                    if (items.TryGetValue(p.ItemHasilID, out var item))
                    {
                        p.ItemHasil = item;
                    }
                }
            }
            return list.OrderByDescending(p => p.TanggalRakitan);
        }

        public async Task<Perakitan?> GetAssemblyByIdAsync(int id)
        {
            var p = await _unitOfWork.Perakitans.GetByIdAsync(id);
            if (p != null)
            {
                p.ItemHasil = await _unitOfWork.Items.GetByIdAsync(p.ItemHasilID);
                var details = await _unitOfWork.DetailPerakitans.FindAsync(d => d.RakitanID == id);
                p.Details = details.ToList();
                foreach (var d in p.Details)
                {
                    d.ItemBahan = await _unitOfWork.Items.GetByIdAsync(d.ItemBahanID);
                }
            }
            return p;
        }

        public async Task<bool> DeleteAssemblyAsync(int id)
        {
            using var transaction = await _unitOfWork.BeginTransactionAsync();
            try
            {
                var p = await _unitOfWork.Perakitans.GetByIdAsync(id);
                if (p != null)
                {
                    var details = await _unitOfWork.DetailPerakitans.FindAsync(dp => dp.RakitanID == id);
                    foreach (var d in details)
                    {
                        _unitOfWork.DetailPerakitans.Remove(d);
                    }

                    _unitOfWork.Perakitans.Remove(p);
                    await _unitOfWork.CompleteAsync();
                    await transaction.CommitAsync();
                    return true;
                }
                return false;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<int> DeleteBatchAssemblyAsync(IEnumerable<int> ids)
        {
            int deletedCount = 0;
            if (ids == null) return 0;
            foreach (var id in ids)
            {
                if (await DeleteAssemblyAsync(id))
                {
                    deletedCount++;
                }
            }
            return deletedCount;
        }
    }

    public interface IAccountingService
    {
        Task<IEnumerable<AkunPerkiraan>> GetAccountsAsync();
        Task<AkunPerkiraan> CreateAccountAsync(AkunPerkiraan akun);
        Task<bool> UpdateAccountAsync(AkunPerkiraan akun);
        Task<bool> DeleteAccountAsync(int akunId);
        Task<IEnumerable<Jurnal>> GetJournalsAsync();
        Task<FinancialReportDto> GetFinancialReportAsync(DateTime startDate, DateTime endDate);
        Task<bool> CreateExpenseAsync(int akunId, decimal nominal, string deskripsi, int userId);
        Task<bool> UpdateExpenseAsync(int jurnalId, int akunId, decimal nominal, string deskripsi);
        Task<bool> DeleteExpenseAsync(int jurnalId);
    }

    public class AccountingService : IAccountingService
    {
        private readonly IUnitOfWork _unitOfWork;
        public AccountingService(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

        public async Task<IEnumerable<AkunPerkiraan>> GetAccountsAsync()
        {
            var accounts = await _unitOfWork.AkunPerkiraans.GetAllAsync();
            return accounts.Where(a => a.IsActive).OrderBy(a => a.KodeAkun);
        }

        public async Task<AkunPerkiraan> CreateAccountAsync(AkunPerkiraan akun)
        {
            if (string.IsNullOrWhiteSpace(akun.KodeAkun) || string.IsNullOrWhiteSpace(akun.NamaAkun))
            {
                throw new ValidationException("Kode Akun dan Nama Akun tidak boleh kosong.");
            }

            var existing = await _unitOfWork.AkunPerkiraans.FindAsync(a => a.KodeAkun == akun.KodeAkun);
            if (existing.Any(a => a.IsActive))
            {
                throw new ValidationException($"Kode Akun '{akun.KodeAkun}' sudah digunakan.");
            }

            akun.IsActive = true;
            if (string.IsNullOrWhiteSpace(akun.TipeAkun)) akun.TipeAkun = "Expense";

            await _unitOfWork.AkunPerkiraans.AddAsync(akun);
            await _unitOfWork.CompleteAsync();
            return akun;
        }

        public async Task<bool> UpdateAccountAsync(AkunPerkiraan akun)
        {
            var existing = await _unitOfWork.AkunPerkiraans.GetByIdAsync(akun.AkunID);
            if (existing == null) throw new NotFoundException("Akun perkiraan tidak ditemukan.");

            existing.KodeAkun = akun.KodeAkun;
            existing.NamaAkun = akun.NamaAkun;
            if (!string.IsNullOrWhiteSpace(akun.TipeAkun)) existing.TipeAkun = akun.TipeAkun;

            _unitOfWork.AkunPerkiraans.Update(existing);
            await _unitOfWork.CompleteAsync();
            return true;
        }

        public async Task<bool> DeleteAccountAsync(int akunId)
        {
            // Core System Accounts (1-9) cannot be deleted
            if (akunId >= 1 && akunId <= 9)
            {
                throw new ValidationException("Akun sistem utama (Kas, Bank, Piutang, Persediaan, Hutang, Modal, Pendapatan, HPP, Biaya Operasional) tidak dapat dihapus.");
            }

            var akun = await _unitOfWork.AkunPerkiraans.GetByIdAsync(akunId);
            if (akun == null) throw new NotFoundException("Akun perkiraan tidak ditemukan.");

            // Check if referenced in any journal transactions
            var journals = await _unitOfWork.Jurnals.FindAsync(j => j.AkunID == akunId);
            if (journals.Any())
            {
                // Soft disable to protect foreign keys & accounting logs
                akun.IsActive = false;
                _unitOfWork.AkunPerkiraans.Update(akun);
                await _unitOfWork.CompleteAsync();
                return true;
            }

            _unitOfWork.AkunPerkiraans.Remove(akun);
            await _unitOfWork.CompleteAsync();
            return true;
        }

        public async Task<IEnumerable<Jurnal>> GetJournalsAsync()
        {
            var journals = await _unitOfWork.Jurnals.GetAllAsync();
            foreach (var j in journals)
            {
                j.Akun = await _unitOfWork.AkunPerkiraans.GetByIdAsync(j.AkunID);
            }
            return journals.OrderByDescending(j => j.TanggalJurnal);
        }

        public async Task<FinancialReportDto> GetFinancialReportAsync(DateTime startDate, DateTime endDate)
        {
            var sales = (await _unitOfWork.Sales.FindAsync(s => s.TanggalTransaksi >= startDate && s.TanggalTransaksi <= endDate && s.Status == "Selesai")).ToList();
            decimal pendapatan = sales.Sum(s => s.Total);

            decimal hppFromDetails = 0;
            var saleIds = sales.Select(s => s.SaleID).ToList();
            if (saleIds.Any())
            {
                var allDetails = (await _unitOfWork.SaleDetails.FindAsync(d => saleIds.Contains(d.SaleID))).ToList();
                var itemIds = allDetails.Select(d => d.ItemID).Distinct().ToList();
                var itemMap = (await _unitOfWork.Items.FindAsync(i => itemIds.Contains(i.ItemID))).ToDictionary(i => i.ItemID);

                foreach (var detail in allDetails)
                {
                    if (itemMap.TryGetValue(detail.ItemID, out var item))
                    {
                        decimal modal = item.PriceBuy > 0 ? item.PriceBuy : (item.PriceSell > 0 ? item.PriceSell * 0.7m : 0);
                        hppFromDetails += (modal * detail.Qty);
                    }
                }
            }

            var journals = await _unitOfWork.Jurnals.FindAsync(j => j.TanggalJurnal >= startDate && j.TanggalJurnal <= endDate);
            decimal journalHpp = journals.Where(j => j.AkunID == 8).Sum(j => j.Debit);
            decimal hpp = hppFromDetails > 0 ? hppFromDetails : journalHpp;

            decimal biayaOperasional = journals.Where(j => j.AkunID == 9).Sum(j => j.Debit);

            decimal labaKotor = pendapatan - hpp;
            decimal labaBersih = labaKotor - biayaOperasional;

            return new FinancialReportDto
            {
                PendapatanPenjualan = pendapatan,
                HPP = hpp,
                LabaKotor = labaKotor,
                BiayaOperasional = biayaOperasional,
                LabaBersih = labaBersih
            };
        }

        public async Task<bool> CreateExpenseAsync(int akunId, decimal nominal, string deskripsi, int userId)
        {
            var akun = await _unitOfWork.AkunPerkiraans.GetByIdAsync(akunId);
            if (akun == null) throw new NotFoundException("Akun perkiraan tidak ditemukan.");

            var journal = new Jurnal
            {
                AkunID = akunId,
                TanggalJurnal = DateTime.Now,
                Deskripsi = deskripsi,
                Debit = nominal,
                Kredit = 0,
                ReferensiTransaksi = $"EXP-{DateTime.Now:yyyyMMddHHmmss}",
                UserID = userId,
                CreatedDate = DateTime.Now
            };

            akun.Saldo += nominal;
            _unitOfWork.AkunPerkiraans.Update(akun);
            await _unitOfWork.Jurnals.AddAsync(journal);
            await _unitOfWork.CompleteAsync();
            return true;
        }

        public async Task<bool> UpdateExpenseAsync(int jurnalId, int akunId, decimal nominal, string deskripsi)
        {
            var journal = await _unitOfWork.Jurnals.GetByIdAsync(jurnalId);
            if (journal == null) throw new NotFoundException("Catatan pengeluaran tidak ditemukan.");

            var oldAkun = await _unitOfWork.AkunPerkiraans.GetByIdAsync(journal.AkunID);
            if (oldAkun != null)
            {
                oldAkun.Saldo -= journal.Debit;
                _unitOfWork.AkunPerkiraans.Update(oldAkun);
            }

            var newAkun = await _unitOfWork.AkunPerkiraans.GetByIdAsync(akunId);
            if (newAkun == null) throw new NotFoundException("Akun perkiraan tidak ditemukan.");

            newAkun.Saldo += nominal;
            _unitOfWork.AkunPerkiraans.Update(newAkun);

            journal.AkunID = akunId;
            journal.Debit = nominal;
            journal.Deskripsi = deskripsi;

            _unitOfWork.Jurnals.Update(journal);
            await _unitOfWork.CompleteAsync();
            return true;
        }

        public async Task<bool> DeleteExpenseAsync(int jurnalId)
        {
            var journal = await _unitOfWork.Jurnals.GetByIdAsync(jurnalId);
            if (journal != null)
            {
                var akun = await _unitOfWork.AkunPerkiraans.GetByIdAsync(journal.AkunID);
                if (akun != null)
                {
                    akun.Saldo -= journal.Debit;
                    _unitOfWork.AkunPerkiraans.Update(akun);
                }
                _unitOfWork.Jurnals.Remove(journal);
                await _unitOfWork.CompleteAsync();
                return true;
            }
            return false;
        }
    }

    public interface IReportService
    {
        Task<DashboardSummaryDto> GetDashboardSummaryAsync();
    }

    public class ReportService : IReportService
    {
        private readonly IUnitOfWork _unitOfWork;
        private readonly IInventoryService _inventoryService;

        public ReportService(IUnitOfWork unitOfWork, IInventoryService inventoryService)
        {
            _unitOfWork = unitOfWork;
            _inventoryService = inventoryService;
        }

        public async Task<DashboardSummaryDto> GetDashboardSummaryAsync()
        {
            var today = DateTime.Today;
            var salesToday = await _unitOfWork.Sales.FindAsync(s => s.TanggalTransaksi >= today && s.Status == "Selesai");

            var lowStockItems = (await _inventoryService.GetLowStockItemsAsync()).ToList();
            var customers = (await _unitOfWork.Customers.GetAllAsync()).ToList();
            var customerMap = customers.ToDictionary(c => c.CustomerID);
            var suppliers = await _unitOfWork.Suppliers.GetAllAsync();

            var recentSalesList = (await _unitOfWork.Sales.GetAllAsync())
                .OrderByDescending(s => s.TanggalTransaksi)
                .Take(5)
                .Select(s => new RecentSaleDto
                {
                    NoNota = s.NoNota,
                    Tanggal = s.TanggalTransaksi,
                    CustomerName = (s.CustomerID.HasValue && customerMap.TryGetValue(s.CustomerID.Value, out var cust)) ? cust.CustomerName : "Umum",
                    Total = s.Total,
                    Status = s.Status
                }).ToList();

            var hutangs = await _unitOfWork.HutangPiutangs.FindAsync(hp => hp.TipeHP == "Hutang" && hp.Status != "Lunas");
            decimal totalHutangSupplier = hutangs.Sum(hp => hp.Jumlah - hp.Terbayar);

            return new DashboardSummaryDto
            {
                TotalPenjualanHariIni = salesToday.Sum(s => s.Total),
                TotalTransaksiHariIni = salesToday.Count(),
                TotalItemStokKritis = lowStockItems.Count,
                TotalPiutangPelanggan = customers.Sum(c => c.TotalPiutang),
                TotalHutangSupplier = totalHutangSupplier,
                LowStockItems = lowStockItems,
                RecentSales = recentSalesList
            };
        }
    }
}
