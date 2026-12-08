using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;

namespace KasirApp.Data.Entities
{
    [Table("Users")]
    public class User
    {
        [Key]
        public int UserID { get; set; }

        [Required, MaxLength(50)]
        public string Username { get; set; } = string.Empty;

        [Required]
        public string PasswordHash { get; set; } = string.Empty;

        [Required, MaxLength(100)]
        public string FullName { get; set; } = string.Empty;

        [Required, MaxLength(20)]
        public string Role { get; set; } = "Kasir"; // Admin, Manager, Supervisor, Kasir, Gudang, Sales

        [MaxLength(100)]
        public string Branch { get; set; } = "Pusat";

        public bool IsActive { get; set; } = true;
        public DateTime CreatedDate { get; set; } = DateTime.Now;
        public DateTime? LastLoginDate { get; set; }
    }

    [Table("Master_Item")]
    public class Item
    {
        [Key]
        public int ItemID { get; set; }

        [Required, MaxLength(50)]
        public string SKU { get; set; } = string.Empty;

        [Required, MaxLength(200)]
        public string ItemName { get; set; } = string.Empty;

        [MaxLength(500)]
        public string Description { get; set; } = string.Empty;

        [MaxLength(100)]
        public string Category { get; set; } = "Aksesoris HP";

        [MaxLength(100)]
        public string Brand { get; set; } = "Generic";

        [Column(TypeName = "decimal(18,2)")]
        public decimal PriceBuy { get; set; }

        [Column(TypeName = "decimal(18,2)")]
        public decimal PriceSell { get; set; }

        public int MinStock { get; set; } = 5;

        [MaxLength(50)]
        public string Barcode { get; set; } = string.Empty;

        [MaxLength(20)]
        public string ItemType { get; set; } = "Barang"; // Barang, Jasa, Rakitan, NonInventory

        [MaxLength(20)]
        public string Status { get; set; } = "Aktif";

        [MaxLength(500)]
        public string PhotoPath { get; set; } = string.Empty;

        public DateTime CreatedDate { get; set; } = DateTime.Now;

        // Navigation
        public virtual ICollection<Stock> Stocks { get; set; } = new List<Stock>();
    }

    [Table("Master_Customer")]
    public class Customer
    {
        [Key]
        public int CustomerID { get; set; }

        [Required, MaxLength(100)]
        public string CustomerName { get; set; } = string.Empty;

        [MaxLength(200)]
        public string Address { get; set; } = string.Empty;

        [MaxLength(20)]
        public string Phone { get; set; } = string.Empty;

        [MaxLength(100)]
        public string Email { get; set; } = string.Empty;

        [MaxLength(20)]
        public string CustomerType { get; set; } = "Retail"; // Retail, Grosir, VIP

        [MaxLength(50)]
        public string Group { get; set; } = "Reguler";

        [Column(TypeName = "decimal(18,2)")]
        public decimal CreditLimit { get; set; } = 0;

        [Column(TypeName = "decimal(18,2)")]
        public decimal TotalPiutang { get; set; } = 0;

        public int LoyaltyPoints { get; set; } = 0;

        [MaxLength(20)]
        public string Status { get; set; } = "Aktif";

        public DateTime CreatedDate { get; set; } = DateTime.Now;
    }

    [Table("Master_Supplier")]
    public class Supplier
    {
        [Key]
        public int SupplierID { get; set; }

        [Required, MaxLength(100)]
        public string SupplierName { get; set; } = string.Empty;

        [MaxLength(200)]
        public string Address { get; set; } = string.Empty;

        [MaxLength(20)]
        public string Phone { get; set; } = string.Empty;

        [MaxLength(100)]
        public string Email { get; set; } = string.Empty;

        [MaxLength(50)]
        public string PaymentTerm { get; set; } = "COD"; // COD, NET 30, NET 60

        [Column(TypeName = "decimal(18,2)")]
        public decimal TotalHutang { get; set; } = 0;

        [MaxLength(20)]
        public string Status { get; set; } = "Aktif";

        public DateTime CreatedDate { get; set; } = DateTime.Now;
    }
}
