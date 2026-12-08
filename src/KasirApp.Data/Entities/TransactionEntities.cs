using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace KasirApp.Data.Entities
{
    [Table("Transaksi_Penjualan")]
    public class Sale
    {
        [Key]
        public int SaleID { get; set; }

        [Required, MaxLength(50)]
        public string NoNota { get; set; } = string.Empty;

        public DateTime TanggalTransaksi { get; set; } = DateTime.Now;

        public int? CustomerID { get; set; }
        public int? SalesPersonID { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal SubTotal { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Diskon { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal PPN { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Total { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Dibayar { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Kembali { get; set; }

        [MaxLength(20)]
        public string MetodePembayaran { get; set; } = "Cash";

        public int UserID { get; set; }

        [MaxLength(20)]
        public string Status { get; set; } = "Selesai";

        [MaxLength(200)]
        public string Keterangan { get; set; } = string.Empty;

        [MaxLength(100)]
        public string? NamaPelanggan { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.Now;

        // Navigation
        [ForeignKey("CustomerID")]
        public virtual Customer? Customer { get; set; }

        [ForeignKey("UserID")]
        public virtual User? User { get; set; }

        public virtual ICollection<SaleDetail> Details { get; set; } = new List<SaleDetail>();
    }

    [Table("Detail_Penjualan")]
    public class SaleDetail
    {
        [Key]
        public int DetailID { get; set; }

        public int SaleID { get; set; }
        public int ItemID { get; set; }

        public int Qty { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal HargaSatuan { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Diskon { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Subtotal { get; set; }

        public string Catatan { get; set; } = string.Empty;

        // Navigation
        [ForeignKey("SaleID")]
        public virtual Sale? Sale { get; set; }

        [ForeignKey("ItemID")]
        public virtual Item? Item { get; set; }
    }

    [Table("Stok")]
    public class Stock
    {
        [Key]
        public int StokID { get; set; }

        public int ItemID { get; set; }

        [MaxLength(100)]
        public string Warehouse { get; set; } = "Gudang Utama";

        public int QtyOnHand { get; set; }
        public int QtyReserved { get; set; }
        public int QtyAvailable { get; set; }

        public DateTime? LastCountDate { get; set; }
        public DateTime ModifiedDate { get; set; } = DateTime.Now;

        [ForeignKey("ItemID")]
        public virtual Item? Item { get; set; }
    }

    [Table("Stok_History")]
    public class StockHistory
    {
        [Key]
        public int HistoryID { get; set; }

        public int ItemID { get; set; }

        public DateTime TanggalTransaksi { get; set; } = DateTime.Now;

        [MaxLength(20)]
        public string TipeTransaksi { get; set; } = "In"; // In, Out, Adjustment

        public int Qty { get; set; }
        public int QtyBefore { get; set; }
        public int QtyAfter { get; set; }

        [MaxLength(200)]
        public string Keterangan { get; set; } = string.Empty;

        public int UserID { get; set; }

        [ForeignKey("ItemID")]
        public virtual Item? Item { get; set; }
    }

    [Table("Hutang_Piutang")]
    public class HutangPiutang
    {
        [Key]
        public int HPID { get; set; }

        [MaxLength(20)]
        public string TipeHP { get; set; } = "Piutang"; // Piutang / Hutang

        public int ReferensiID { get; set; } // SaleID or PurchaseID

        public int? CustomerID { get; set; }
        public int? SupplierID { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Jumlah { get; set; }

        public DateTime TanggalJatuhTempo { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Terbayar { get; set; }

        [MaxLength(20)]
        public string Status { get; set; } = "Belum"; // Belum, Sebagian, Lunas

        public int UserID { get; set; }
        public int? JumlahCicilanRencana { get; set; }
        public DateTime CreatedDate { get; set; } = DateTime.Now;
    }

    [Table("Pembayaran")]
    public class Pembayaran
    {
        [Key]
        public int PembayaranID { get; set; }

        public int HutangPiutangID { get; set; }
        public DateTime TanggalPembayaran { get; set; } = DateTime.Now;

        [Column(TypeName = "decimal(18,2)")]
        public decimal Jumlah { get; set; }

        [MaxLength(20)]
        public string MetodePembayaran { get; set; } = "Cash";

        public int UserID { get; set; }

        [MaxLength(200)]
        public string Keterangan { get; set; } = string.Empty;

        [ForeignKey("HutangPiutangID")]
        public virtual HutangPiutang? HutangPiutang { get; set; }
    }

    [Table("Cicilan_Pembayaran")]
    public class CicilanPembayaran
    {
        [Key]
        public int CicilanID { get; set; }

        public int HPID { get; set; }
        public DateTime TanggalBayar { get; set; } = DateTime.Now;

        [Column(TypeName = "decimal(18,2)")]
        public decimal JumlahDibayar { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal SisaSetelahBayar { get; set; }

        [MaxLength(50)]
        public string MetodePembayaran { get; set; } = "Cash";

        [MaxLength(200)]
        public string? Catatan { get; set; }

        public int UserID { get; set; }
        public DateTime CreatedDate { get; set; } = DateTime.Now;

        [ForeignKey("HPID")]
        public virtual HutangPiutang? HutangPiutang { get; set; }
    }
}
