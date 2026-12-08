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
    public class CustomerCreditPaymentResult
    {
        public string NoKwitansi { get; set; } = string.Empty;
        public DateTime Tanggal { get; set; } = DateTime.Now;
        public string CustomerName { get; set; } = string.Empty;
        public decimal PiutangAwal { get; set; }
        public decimal JumlahBayar { get; set; }
        public decimal SisaPiutang { get; set; }
        public string MetodeBayar { get; set; } = string.Empty;
        public string Keterangan { get; set; } = string.Empty;
    }

    public interface ICustomerService
    {
        Task<IEnumerable<Customer>> GetAllCustomersAsync();
        Task<Customer> CreateCustomerAsync(Customer customer);
        Task<bool> UpdateCustomerAsync(Customer customer);
        Task<bool> DeleteCustomerAsync(int customerId);
        Task<CustomerCreditPaymentResult> PayCustomerCreditAsync(int customerId, decimal jumlahBayar, string metodeBayar, string keterangan, int userId);
    }

    public class CustomerService : ICustomerService
    {
        private readonly IUnitOfWork _unitOfWork;

        public CustomerService(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

        public async Task<IEnumerable<Customer>> GetAllCustomersAsync() => await _unitOfWork.Customers.GetAllAsync();

        public async Task<Customer> CreateCustomerAsync(Customer customer)
        {
            await _unitOfWork.Customers.AddAsync(customer);
            await _unitOfWork.CompleteAsync();
            return customer;
        }

        public async Task<bool> UpdateCustomerAsync(Customer customer)
        {
            _unitOfWork.Customers.Update(customer);
            await _unitOfWork.CompleteAsync();
            return true;
        }

        public async Task<bool> DeleteCustomerAsync(int customerId)
        {
            var customer = await _unitOfWork.Customers.GetByIdAsync(customerId);
            if (customer == null) return false;

            // Cek apakah customer sudah digunakan dalam transaksi
            var hasSales = (await _unitOfWork.Sales.FindAsync(s => s.CustomerID == customerId)).Any();
            var hasHutangPiutang = (await _unitOfWork.HutangPiutangs.FindAsync(hp => hp.CustomerID == customerId)).Any();

            if (hasSales || hasHutangPiutang)
            {
                // Soft delete: lindungi integritas histori transaksi
                customer.Status = "Nonaktif";
                _unitOfWork.Customers.Update(customer);
                await _unitOfWork.CompleteAsync();
                return true;
            }

            _unitOfWork.Customers.Remove(customer);
            await _unitOfWork.CompleteAsync();
            return true;
        }

        public async Task<CustomerCreditPaymentResult> PayCustomerCreditAsync(int customerId, decimal jumlahBayar, string metodeBayar, string keterangan, int userId)
        {
            if (jumlahBayar <= 0) throw new ValidationException("Jumlah pembayaran cicilan harus lebih dari 0.");

            using var transaction = await _unitOfWork.BeginTransactionAsync();
            try
            {
                var customer = await _unitOfWork.Customers.GetByIdAsync(customerId);
                if (customer == null) throw new NotFoundException("Pelanggan tidak ditemukan.");

                if (customer.TotalPiutang <= 0) throw new ValidationException($"Pelanggan '{customer.CustomerName}' tidak memiliki sisa piutang/hutang.");

                decimal piutangAwal = customer.TotalPiutang;

                customer.TotalPiutang -= jumlahBayar;
                if (customer.TotalPiutang < 0) customer.TotalPiutang = 0;

                _unitOfWork.Customers.Update(customer);

                // Update HutangPiutang record if exists
                var hpList = await _unitOfWork.HutangPiutangs.FindAsync(hp => hp.CustomerID == customerId && hp.TipeHP == "Piutang" && hp.Status != "Lunas");
                var hp = hpList.FirstOrDefault();

                if (hp != null)
                {
                    hp.Terbayar += jumlahBayar;
                    if (hp.Terbayar >= hp.Jumlah) hp.Status = "Lunas";
                    else hp.Status = "Sebagian";
                    _unitOfWork.HutangPiutangs.Update(hp);
                }
                else
                {
                    hp = new HutangPiutang
                    {
                        TipeHP = "Piutang",
                        ReferensiID = 0,
                        CustomerID = customerId,
                        Jumlah = piutangAwal,
                        TanggalJatuhTempo = DateTime.Now.AddDays(30),
                        Terbayar = jumlahBayar,
                        Status = (jumlahBayar >= piutangAwal) ? "Lunas" : "Sebagian",
                        UserID = userId,
                        CreatedDate = DateTime.Now
                    };
                    await _unitOfWork.HutangPiutangs.AddAsync(hp);
                    await _unitOfWork.CompleteAsync();
                }

                int hpId = hp.HPID;
                var now = DateTime.Now;
                var refNo = $"KWIT-{now:yyyyMMdd}-{now:HHmmss}";

                // Record Pembayaran
                await _unitOfWork.Pembayarans.AddAsync(new Pembayaran
                {
                    HutangPiutangID = hpId,
                    TanggalPembayaran = now,
                    Jumlah = jumlahBayar,
                    MetodePembayaran = metodeBayar,
                    Keterangan = $"Cicilan/Pelunasan Piutang {customer.CustomerName}: {keterangan}",
                    UserID = userId
                });

                // Debit Kas/Bank, Credit Piutang Usaha (1100)
                int akunKasBankId = (metodeBayar == "BankTransfer" || metodeBayar == "EWallet" || metodeBayar == "DebitCard" || metodeBayar == "QRIS") ? 2 : 1;
                await _unitOfWork.Jurnals.AddAsync(new Jurnal
                {
                    TanggalJurnal = now,
                    AkunID = akunKasBankId,
                    Debit = jumlahBayar,
                    Kredit = 0,
                    Deskripsi = $"Penerimaan Cicilan Piutang {customer.CustomerName}",
                    ReferensiTransaksi = refNo,
                    UserID = userId
                });

                await _unitOfWork.Jurnals.AddAsync(new Jurnal
                {
                    TanggalJurnal = now,
                    AkunID = 3, // 1100 - Piutang Usaha
                    Debit = 0,
                    Kredit = jumlahBayar,
                    Deskripsi = $"Pengurangan Piutang Usaha {customer.CustomerName}",
                    ReferensiTransaksi = refNo,
                    UserID = userId
                });

                // Update Saldo Akun Finansial: Kas/Bank bertambah, Piutang Usaha berkurang
                var akunKasBank = await _unitOfWork.AkunPerkiraans.GetByIdAsync(akunKasBankId);
                if (akunKasBank != null)
                {
                    akunKasBank.Saldo += jumlahBayar;
                    _unitOfWork.AkunPerkiraans.Update(akunKasBank);
                }

                var akunPiutang = await _unitOfWork.AkunPerkiraans.GetByIdAsync(3);
                if (akunPiutang != null)
                {
                    akunPiutang.Saldo -= jumlahBayar;
                    _unitOfWork.AkunPerkiraans.Update(akunPiutang);
                }

                await _unitOfWork.CompleteAsync();
                await transaction.CommitAsync();

                return new CustomerCreditPaymentResult
                {
                    NoKwitansi = refNo,
                    Tanggal = now,
                    CustomerName = customer.CustomerName,
                    PiutangAwal = piutangAwal,
                    JumlahBayar = jumlahBayar,
                    SisaPiutang = customer.TotalPiutang,
                    MetodeBayar = metodeBayar,
                    Keterangan = string.IsNullOrWhiteSpace(keterangan) ? "Pembayaran Cicilan Piutang Toko" : keterangan
                };
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }
    }

    public interface ISupplierService
    {
        Task<IEnumerable<Supplier>> GetAllSuppliersAsync();
        Task<Supplier?> GetSupplierByIdAsync(int supplierId);
        Task<Supplier> CreateSupplierAsync(Supplier supplier);
        Task<bool> UpdateSupplierAsync(Supplier supplier);
        Task<bool> DeleteSupplierAsync(int supplierId);
    }

    public class SupplierService : ISupplierService
    {
        private readonly IUnitOfWork _unitOfWork;

        public SupplierService(IUnitOfWork unitOfWork) => _unitOfWork = unitOfWork;

        public async Task<IEnumerable<Supplier>> GetAllSuppliersAsync() => await _unitOfWork.Suppliers.GetAllAsync();

        public async Task<Supplier?> GetSupplierByIdAsync(int supplierId) => await _unitOfWork.Suppliers.GetByIdAsync(supplierId);

        public async Task<Supplier> CreateSupplierAsync(Supplier supplier)
        {
            supplier.CreatedDate = DateTime.Now;
            await _unitOfWork.Suppliers.AddAsync(supplier);
            await _unitOfWork.CompleteAsync();
            return supplier;
        }

        public async Task<bool> UpdateSupplierAsync(Supplier supplier)
        {
            _unitOfWork.Suppliers.Update(supplier);
            await _unitOfWork.CompleteAsync();
            return true;
        }

        public async Task<bool> DeleteSupplierAsync(int supplierId)
        {
            var supplier = await _unitOfWork.Suppliers.GetByIdAsync(supplierId);
            if (supplier == null) return false;

            var hasHutangPiutang = (await _unitOfWork.HutangPiutangs.FindAsync(hp => hp.SupplierID == supplierId)).Any();

            if (hasHutangPiutang)
            {
                supplier.Status = "Nonaktif";
                _unitOfWork.Suppliers.Update(supplier);
                await _unitOfWork.CompleteAsync();
                return true;
            }

            _unitOfWork.Suppliers.Remove(supplier);
            await _unitOfWork.CompleteAsync();
            return true;
        }
    }
}
