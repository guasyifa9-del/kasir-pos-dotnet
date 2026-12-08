using System;
using System.Collections.Generic;

namespace KasirApp.Business.DTOs
{
    public class UserDto
    {
        public int UserID { get; set; }
        public string Username { get; set; } = string.Empty;
        public string FullName { get; set; } = string.Empty;
        public string Role { get; set; } = string.Empty;
        public string Branch { get; set; } = string.Empty;
        public bool IsActive { get; set; } = true;
    }

    public class CreateSaleDto
    {
        public int? CustomerID { get; set; }
        public int UserID { get; set; }
        public decimal SubTotal { get; set; }
        public decimal Diskon { get; set; }
        public decimal PPN { get; set; }
        public decimal Total { get; set; }
        public decimal Dibayar { get; set; }
        public decimal Kembali { get; set; }
        public string MetodePembayaran { get; set; } = "Cash";
        public string Keterangan { get; set; } = string.Empty;
        public string? NamaPelanggan { get; set; }
        public string? NoHP { get; set; }
        public string? EstimasiSelesai { get; set; }
        public int? JumlahCicilanRencana { get; set; }
        public List<SaleItemDto> Items { get; set; } = new List<SaleItemDto>();
    }

    public class QuickCustomerDto
    {
        public string Name { get; set; } = string.Empty;
        public string Phone { get; set; } = string.Empty;
        public string CustomerType { get; set; } = "Retail";
        public decimal CreditLimit { get; set; }
    }

    public class UpdateCreditLimitDto
    {
        public int CustomerID { get; set; }
        public decimal CreditLimit { get; set; }
    }

    public class PayInstallmentDto
    {
        public int HPID { get; set; }
        public decimal AmountPaid { get; set; }
        public string PaymentMethod { get; set; } = "Cash";
        public string? Catatan { get; set; }
    }

    public class QuickServiceDto
    {
        public string Name { get; set; } = string.Empty;
        public decimal Price { get; set; }
    }

    public class SaleItemDto
    {
        public int ItemID { get; set; }
        public string SKU { get; set; } = string.Empty;
        public string ItemName { get; set; } = string.Empty;
        public int Qty { get; set; }
        public decimal HargaSatuan { get; set; }
        public decimal Diskon { get; set; }
        public decimal Subtotal { get; set; }
        public string Catatan { get; set; } = string.Empty;
    }

    public class ItemDto
    {
        public int ItemID { get; set; }
        public string SKU { get; set; } = string.Empty;
        public string ItemName { get; set; } = string.Empty;
        public string Category { get; set; } = string.Empty;
        public string Brand { get; set; } = string.Empty;
        public decimal PriceBuy { get; set; }
        public decimal PriceSell { get; set; }
        public int MinStock { get; set; }
        public int StockAvailable { get; set; }
        public string Barcode { get; set; } = string.Empty;
        public string ItemType { get; set; } = "Barang";
        public string PhotoPath { get; set; } = string.Empty;
        public string Status { get; set; } = "Aktif";

        public bool IsPhysicalStock
        {
            get
            {
                var type = ItemType?.Trim() ?? "";
                var cat = Category?.Trim() ?? "";

                if (type.Equals("Jasa", StringComparison.OrdinalIgnoreCase) ||
                    type.Equals("Layanan", StringComparison.OrdinalIgnoreCase) ||
                    type.Equals("NonInventory", StringComparison.OrdinalIgnoreCase) ||
                    type.Equals("NonStok", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                if (cat.Equals("Jasa / Service", StringComparison.OrdinalIgnoreCase) ||
                    cat.Equals("Jasa/Service", StringComparison.OrdinalIgnoreCase) ||
                    cat.Equals("Jasa / Non-Stok", StringComparison.OrdinalIgnoreCase))
                {
                    return false;
                }

                return true;
            }
        }

        public bool IsJasaOrRakitan
        {
            get
            {
                var type = ItemType?.Trim() ?? "";
                var cat = Category?.Trim() ?? "";

                // Klasifikasi utama: berdasarkan ItemType saja
                // ItemType "Rakitan" TIDAK dimasukkan karena barang rakitan fisik
                // harus tetap tampil di inventaris (ItemType "Rakitan" = produk fisik hasil perakitan)
                if (type.Equals("Jasa", StringComparison.OrdinalIgnoreCase) ||
                    type.Equals("Layanan", StringComparison.OrdinalIgnoreCase) ||
                    type.Equals("NonInventory", StringComparison.OrdinalIgnoreCase) ||
                    type.Equals("NonStok", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                // Fallback Category: hanya untuk data legacy tanpa ItemType yang benar.
                // Hanya menangkap category yang memang jelas bukan stok fisik.
                // TIDAK menggunakan Contains("Rakitan") karena menangkap "Paket Rakitan" dll
                // yang merupakan barang fisik.
                // TIDAK menggunakan SKU prefix karena banyak barang fisik dengan SKU RKT-.
                if (cat.Equals("Jasa / Service", StringComparison.OrdinalIgnoreCase) ||
                    cat.Equals("Jasa/Service", StringComparison.OrdinalIgnoreCase) ||
                    cat.Equals("Jasa / Non-Stok", StringComparison.OrdinalIgnoreCase))
                {
                    return true;
                }

                return false;
            }
        }
    }

    public class StockOpnameDto
    {
        public int ItemID { get; set; }
        public int PhysicalQty { get; set; }
        public string Keterangan { get; set; } = string.Empty;
        public int UserID { get; set; }
    }

    public class CreateAssemblyDto
    {
        public int ItemHasilID { get; set; }
        public string? CustomItemHasilName { get; set; }
        public bool IsJasa { get; set; }
        public int QtyHasil { get; set; }
        public decimal BiayaProduksi { get; set; }
        public decimal BiayaOverhead { get; set; }
        public int UserID { get; set; }
        public List<AssemblyComponentDto> Components { get; set; } = new List<AssemblyComponentDto>();
    }

    public class AssemblyComponentDto
    {
        public int ItemBahanID { get; set; }
        public int QtyBahan { get; set; }
    }

    public class DashboardSummaryDto
    {
        public decimal TotalPenjualanHariIni { get; set; }
        public int TotalTransaksiHariIni { get; set; }
        public int TotalItemStokKritis { get; set; }
        public decimal TotalPiutangPelanggan { get; set; }
        public decimal TotalHutangSupplier { get; set; }
        public List<ItemDto> LowStockItems { get; set; } = new List<ItemDto>();
        public List<RecentSaleDto> RecentSales { get; set; } = new List<RecentSaleDto>();
    }

    public class RecentSaleDto
    {
        public string NoNota { get; set; } = string.Empty;
        public DateTime Tanggal { get; set; }
        public string CustomerName { get; set; } = string.Empty;
        public decimal Total { get; set; }
        public string Status { get; set; } = string.Empty;
    }

    public class FinancialReportDto
    {
        public decimal PendapatanPenjualan { get; set; }
        public decimal HPP { get; set; }
        public decimal LabaKotor { get; set; }
        public decimal BiayaOperasional { get; set; }
        public decimal LabaBersih { get; set; }
    }
}
