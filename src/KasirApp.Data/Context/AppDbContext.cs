using Microsoft.EntityFrameworkCore;
using KasirApp.Data.Entities;
using KasirApp.Common.Utilities;

namespace KasirApp.Data.Context
{
    public class AppDbContext : DbContext
    {
        public AppDbContext(DbContextOptions<AppDbContext> options) : base(options) { }

        public DbSet<User> Users { get; set; } = null!;
        public DbSet<Item> Items { get; set; } = null!;
        public DbSet<Customer> Customers { get; set; } = null!;
        public DbSet<Supplier> Suppliers { get; set; } = null!;
        public DbSet<Sale> Sales { get; set; } = null!;
        public DbSet<SaleDetail> SaleDetails { get; set; } = null!;
        public DbSet<Stock> Stocks { get; set; } = null!;
        public DbSet<StockHistory> StockHistories { get; set; } = null!;
        public DbSet<HutangPiutang> HutangPiutangs { get; set; } = null!;
        public DbSet<Pembayaran> Pembayarans { get; set; } = null!;
        public DbSet<AkunPerkiraan> AkunPerkiraans { get; set; } = null!;
        public DbSet<Jurnal> Jurnals { get; set; } = null!;
        public DbSet<Perakitan> Perakitans { get; set; } = null!;
        public DbSet<DetailPerakitan> DetailPerakitans { get; set; } = null!;
        public DbSet<CicilanPembayaran> CicilanPembayarans { get; set; } = null!;
        public DbSet<AuditLog> AuditLogs { get; set; } = null!;

        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            base.OnModelCreating(modelBuilder);

            // Indexes for Performance & Scalability (Skala Ribuan Data)
            modelBuilder.Entity<Item>().HasIndex(i => i.SKU).IsUnique();
            modelBuilder.Entity<Item>().HasIndex(i => i.Barcode);
            modelBuilder.Entity<Item>().HasIndex(i => i.ItemName);
            modelBuilder.Entity<Item>().HasIndex(i => i.Category);
            modelBuilder.Entity<Stock>().HasIndex(s => s.ItemID);

            modelBuilder.Entity<User>().HasIndex(u => u.Username).IsUnique();
            modelBuilder.Entity<Sale>().HasIndex(s => s.NoNota).IsUnique();
            modelBuilder.Entity<Sale>().HasIndex(s => s.TanggalTransaksi);

            // Seed Data Initial Users
            var adminPasswordHash = CryptoUtil.HashPassword("admin123");
            var kasirPasswordHash = CryptoUtil.HashPassword("kasir123");

            modelBuilder.Entity<User>().HasData(
                new User
                {
                    UserID = 1,
                    Username = "admin",
                    PasswordHash = adminPasswordHash,
                    FullName = "Administrator POS",
                    Role = "Admin",
                    Branch = "Pusat",
                    IsActive = true
                },
                new User
                {
                    UserID = 2,
                    Username = "kasir",
                    PasswordHash = kasirPasswordHash,
                    FullName = "Kasir Utama",
                    Role = "Kasir",
                    Branch = "Pusat",
                    IsActive = true
                }
            );

            // Seed Data Chart of Accounts
            modelBuilder.Entity<AkunPerkiraan>().HasData(
                new AkunPerkiraan { AkunID = 1, KodeAkun = "1000", NamaAkun = "Kas Utama", TipeAkun = "Asset", SaldoAwal = 5000000, Saldo = 5000000 },
                new AkunPerkiraan { AkunID = 2, KodeAkun = "1001", NamaAkun = "Bank BCA", TipeAkun = "Asset", SaldoAwal = 20000000, Saldo = 20000000 },
                new AkunPerkiraan { AkunID = 3, KodeAkun = "1100", NamaAkun = "Piutang Usaha", TipeAkun = "Asset", SaldoAwal = 0, Saldo = 0 },
                new AkunPerkiraan { AkunID = 4, KodeAkun = "1200", NamaAkun = "Persediaan Barang", TipeAkun = "Asset", SaldoAwal = 15000000, Saldo = 15000000 },
                new AkunPerkiraan { AkunID = 5, KodeAkun = "2000", NamaAkun = "Hutang Usaha", TipeAkun = "Liability", SaldoAwal = 0, Saldo = 0 },
                new AkunPerkiraan { AkunID = 6, KodeAkun = "3000", NamaAkun = "Modal Pemilik", TipeAkun = "Equity", SaldoAwal = 40000000, Saldo = 40000000 },
                new AkunPerkiraan { AkunID = 7, KodeAkun = "4000", NamaAkun = "Pendapatan Penjualan", TipeAkun = "Revenue", SaldoAwal = 0, Saldo = 0 },
                new AkunPerkiraan { AkunID = 8, KodeAkun = "5000", NamaAkun = "Harga Pokok Penjualan (HPP)", TipeAkun = "Expense", SaldoAwal = 0, Saldo = 0 },
                new AkunPerkiraan { AkunID = 9, KodeAkun = "6000", NamaAkun = "Biaya Operasional", TipeAkun = "Expense", SaldoAwal = 0, Saldo = 0 }
            );

            // Seed Master Customer (Hanya Pelanggan Umum Default)
            modelBuilder.Entity<Customer>().HasData(
                new Customer { CustomerID = 1, CustomerName = "Pelanggan Umum (Walk-In)", Phone = "0800000000", CustomerType = "Retail", Group = "Reguler", Status = "Aktif", CreatedDate = new DateTime(2026, 1, 1, 0, 0, 0) }
            );
        }
    }
}
