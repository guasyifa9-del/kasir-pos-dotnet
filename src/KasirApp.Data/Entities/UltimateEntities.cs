using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace KasirApp.Data.Entities
{
    [Table("Akun_Perkiraan")]
    public class AkunPerkiraan
    {
        [Key]
        public int AkunID { get; set; }

        [Required, MaxLength(50)]
        public string KodeAkun { get; set; } = string.Empty;

        [Required, MaxLength(200)]
        public string NamaAkun { get; set; } = string.Empty;

        [MaxLength(50)]
        public string TipeAkun { get; set; } = "Asset"; // Asset, Liability, Equity, Revenue, Expense

        [Column(TypeName = "decimal(18,2)")]
        public decimal SaldoAwal { get; set; } = 0;

        [Column(TypeName = "decimal(18,2)")]
        public decimal Saldo { get; set; } = 0;

        public bool IsActive { get; set; } = true;
    }

    [Table("Jurnal")]
    public class Jurnal
    {
        [Key]
        public int JurnalID { get; set; }

        public DateTime TanggalJurnal { get; set; } = DateTime.Now;

        public int AkunID { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal Debit { get; set; } = 0;

        [Column(TypeName = "decimal(18,2)")]
        public decimal Kredit { get; set; } = 0;

        [MaxLength(200)]
        public string Deskripsi { get; set; } = string.Empty;

        [MaxLength(50)]
        public string ReferensiTransaksi { get; set; } = string.Empty;

        public int UserID { get; set; }

        public DateTime CreatedDate { get; set; } = DateTime.Now;

        [ForeignKey("AkunID")]
        public virtual AkunPerkiraan? Akun { get; set; }
    }

    [Table("Perakitan")]
    public class Perakitan
    {
        [Key]
        public int RakitanID { get; set; }

        [Required, MaxLength(50)]
        public string NoRakitan { get; set; } = string.Empty;

        public DateTime TanggalRakitan { get; set; } = DateTime.Now;

        public int ItemHasilID { get; set; } // Finished assembly product
        public int QtyHasil { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal BiayaProduksi { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal BiayaOverhead { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal HargaPokok { get; set; }

        [MaxLength(20)]
        public string Status { get; set; } = "Diproses";

        public DateTime? TanggalSelesai { get; set; }
        public int? SaleID { get; set; }

        [MaxLength(200)]
        public string? NamaPelanggan { get; set; }

        [MaxLength(50)]
        public string? NoHP { get; set; }

        [MaxLength(100)]
        public string? EstimasiSelesai { get; set; }

        public int UserID { get; set; }
        public DateTime CreatedDate { get; set; } = DateTime.Now;

        [ForeignKey("ItemHasilID")]
        public virtual Item? ItemHasil { get; set; }

        [ForeignKey("SaleID")]
        public virtual Sale? Sale { get; set; }

        public virtual ICollection<DetailPerakitan> Details { get; set; } = new List<DetailPerakitan>();
    }

    [Table("Detail_Perakitan")]
    public class DetailPerakitan
    {
        [Key]
        public int DetailID { get; set; }

        public int RakitanID { get; set; }
        public int ItemBahanID { get; set; } // Raw component item
        public int QtyBahan { get; set; }

        [ForeignKey("RakitanID")]
        public virtual Perakitan? Perakitan { get; set; }

        [ForeignKey("ItemBahanID")]
        public virtual Item? ItemBahan { get; set; }
    }

    [Table("Audit_Log")]
    public class AuditLog
    {
        [Key]
        public int LogID { get; set; }

        public int UserID { get; set; }

        [Required, MaxLength(100)]
        public string Aktivitas { get; set; } = string.Empty;

        [MaxLength(500)]
        public string Detail { get; set; } = string.Empty;

        public DateTime TanggalAktivitas { get; set; } = DateTime.Now;

        [ForeignKey("UserID")]
        public virtual User? User { get; set; }
    }
}
