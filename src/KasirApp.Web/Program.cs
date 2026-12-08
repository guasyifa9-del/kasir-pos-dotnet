using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.EntityFrameworkCore;
using KasirApp.Data.Context;
using KasirApp.Data.Repositories;
using KasirApp.Business.Services;
using KasirApp.Web.Services;

try
{
    var builder = WebApplication.CreateBuilder(args);

    // Offline Localhost & LAN Wi-Fi Access (IPv4 Binding - Kompatibel dengan semua PC Windows)
    builder.WebHost.UseUrls("http://0.0.0.0:5159");

// Add Controllers with Views
builder.Services.AddControllersWithViews();

// Add DbContext (SQLite) — path database berdasarkan ContentRootPath
// ContentRootPath = working directory saat startup:
//   - Development (dotnet run): src/KasirApp.Web/
//   - Publish (Jalankan_Kasir.bat): publish/
var dbPath = Path.Combine(builder.Environment.ContentRootPath, "KasirDB.db");
var connectionString = $"Data Source={dbPath};";
Console.WriteLine($"[KasirApp] Database path: {dbPath}");
Console.WriteLine($"[KasirApp] Database exists: {File.Exists(dbPath)}");
builder.Services.AddDbContext<AppDbContext>(options =>
    options.UseSqlite(connectionString));

// Add Session Authentication Cookie (Meminta Login Setiap Buka App)
builder.Services.AddAuthentication(CookieAuthenticationDefaults.AuthenticationScheme)
    .AddCookie(options =>
    {
        options.LoginPath = "/Account/Login";
        options.AccessDeniedPath = "/Account/AccessDenied";
        options.ExpireTimeSpan = TimeSpan.FromHours(8);
        options.SlidingExpiration = false;
        options.Cookie.Name = "KasirAppAuthCookie";
        options.Cookie.HttpOnly = true;
        options.Cookie.SameSite = SameSiteMode.Lax;
        options.Cookie.SecurePolicy = CookieSecurePolicy.SameAsRequest;
    });

// Add Data Layer DI
builder.Services.AddScoped(typeof(IRepository<>), typeof(Repository<>));
builder.Services.AddScoped<IUnitOfWork, UnitOfWork>();

// Add Business Services DI
builder.Services.AddScoped<IAuthService, AuthService>();
builder.Services.AddScoped<ISalesService, SalesService>();
builder.Services.AddScoped<IInventoryService, InventoryService>();
builder.Services.AddScoped<ICustomerService, CustomerService>();
builder.Services.AddScoped<ISupplierService, SupplierService>();
builder.Services.AddScoped<IAssemblyService, AssemblyService>();
builder.Services.AddScoped<IAccountingService, AccountingService>();
builder.Services.AddScoped<IReportService, ReportService>();

// Add Printer ESC/POS Services DI
builder.Services.AddSingleton<PrinterSettingsService>();
builder.Services.AddSingleton<RawPrinterService>();
builder.Services.AddSingleton<LogoCache>();
builder.Services.AddScoped<ReceiptBuilder>();

var app = builder.Build();

// Auto-Ensure Database & Seed Data Created on Startup
using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<AppDbContext>();
    dbContext.Database.EnsureCreated();

    // Auto-patch missing SQLite columns if database pre-existed
    try
    {
        var connection = dbContext.Database.GetDbConnection();
        connection.Open();

        void EnsureColumn(string table, string column, string columnDef)
        {
            try
            {
                using var cmd = connection.CreateCommand();
                cmd.CommandText = $"PRAGMA table_info({table});";
                using var reader = cmd.ExecuteReader();
                bool exists = false;
                while (reader.Read())
                {
                    if (string.Equals(reader["name"]?.ToString(), column, StringComparison.OrdinalIgnoreCase))
                    {
                        exists = true;
                        break;
                    }
                }
                reader.Close();

                if (!exists)
                {
                    using var alterCmd = connection.CreateCommand();
                    alterCmd.CommandText = $"ALTER TABLE {table} ADD COLUMN {column} {columnDef};";
                    alterCmd.ExecuteNonQuery();
                }
            }
            catch (Exception ex) { Console.WriteLine($"[KasirApp] Auto-patch warning: {table}.{column} — {ex.Message}"); }
        }

        // Master_Item columns auto-patch
        EnsureColumn("Master_Item", "Description", "TEXT DEFAULT ''");
        EnsureColumn("Master_Item", "Category", "TEXT DEFAULT 'Aksesoris HP'");
        EnsureColumn("Master_Item", "Brand", "TEXT DEFAULT 'Generic'");
        EnsureColumn("Master_Item", "PriceBuy", "NUMERIC DEFAULT 0");
        EnsureColumn("Master_Item", "PriceSell", "NUMERIC DEFAULT 0");
        EnsureColumn("Master_Item", "MinStock", "INTEGER DEFAULT 5");
        EnsureColumn("Master_Item", "Barcode", "TEXT DEFAULT ''");
        EnsureColumn("Master_Item", "ItemType", "TEXT DEFAULT 'Barang'");
        EnsureColumn("Master_Item", "Status", "TEXT DEFAULT 'Aktif'");
        EnsureColumn("Master_Item", "PhotoPath", "TEXT DEFAULT ''");
        EnsureColumn("Master_Item", "CreatedDate", "TEXT DEFAULT CURRENT_TIMESTAMP");

        // Detail_Penjualan column auto-patch
        EnsureColumn("Detail_Penjualan", "Catatan", "TEXT DEFAULT ''");

        // Transaksi_Penjualan column auto-patch
        EnsureColumn("Transaksi_Penjualan", "NamaPelanggan", "TEXT NULL");

        // Perakitan column auto-patch
        EnsureColumn("Perakitan", "TanggalSelesai", "TEXT NULL");
        EnsureColumn("Perakitan", "SaleID", "INTEGER NULL");
        EnsureColumn("Perakitan", "NamaPelanggan", "TEXT NULL");
        EnsureColumn("Perakitan", "NoHP", "TEXT NULL");
        EnsureColumn("Perakitan", "EstimasiSelesai", "TEXT NULL");

        // Stok column auto-patch (tabel = "Stok" sesuai entity [Table("Stok")])
        EnsureColumn("Stok", "Warehouse", "TEXT DEFAULT 'Gudang Utama'");
        EnsureColumn("Stok", "QtyOnHand", "INTEGER DEFAULT 0");
        EnsureColumn("Stok", "QtyAvailable", "INTEGER DEFAULT 0");
        EnsureColumn("Stok", "QtyReserved", "INTEGER DEFAULT 0");

        // Perakitan column auto-patch
        EnsureColumn("Perakitan", "NoRakitan", "TEXT DEFAULT ''");
        EnsureColumn("Perakitan", "TanggalRakitan", "TEXT DEFAULT CURRENT_TIMESTAMP");
        EnsureColumn("Perakitan", "ItemHasilID", "INTEGER DEFAULT 0");
        EnsureColumn("Perakitan", "QtyHasil", "INTEGER DEFAULT 1");
        EnsureColumn("Perakitan", "BiayaProduksi", "NUMERIC DEFAULT 0");
        EnsureColumn("Perakitan", "BiayaOverhead", "NUMERIC DEFAULT 0");
        EnsureColumn("Perakitan", "HargaPokok", "NUMERIC DEFAULT 0");
        EnsureColumn("Perakitan", "Status", "TEXT DEFAULT 'Selesai'");
        EnsureColumn("Perakitan", "UserID", "INTEGER DEFAULT 1");
        EnsureColumn("Perakitan", "CreatedDate", "TEXT DEFAULT CURRENT_TIMESTAMP");

        // Detail_Perakitan column auto-patch
        EnsureColumn("Detail_Perakitan", "RakitanID", "INTEGER DEFAULT 0");
        EnsureColumn("Detail_Perakitan", "ItemBahanID", "INTEGER DEFAULT 0");
        EnsureColumn("Detail_Perakitan", "QtyBahan", "INTEGER DEFAULT 1");

        // Hutang_Piutang & Cicilan_Pembayaran auto-patch
        EnsureColumn("Hutang_Piutang", "JumlahCicilanRencana", "INTEGER NULL");

        using (var createTableCmd = connection.CreateCommand())
        {
            createTableCmd.CommandText = @"
                CREATE TABLE IF NOT EXISTS Cicilan_Pembayaran (
                    CicilanID INTEGER PRIMARY KEY AUTOINCREMENT,
                    HPID INTEGER NOT NULL,
                    TanggalBayar TEXT DEFAULT CURRENT_TIMESTAMP,
                    JumlahDibayar NUMERIC DEFAULT 0,
                    SisaSetelahBayar NUMERIC DEFAULT 0,
                    MetodePembayaran TEXT DEFAULT 'Cash',
                    Catatan TEXT NULL,
                    UserID INTEGER DEFAULT 1,
                    CreatedDate TEXT DEFAULT CURRENT_TIMESTAMP
                );";
            createTableCmd.ExecuteNonQuery();
        }

        EnsureColumn("Cicilan_Pembayaran", "HPID", "INTEGER DEFAULT 0");
        EnsureColumn("Cicilan_Pembayaran", "TanggalBayar", "TEXT DEFAULT CURRENT_TIMESTAMP");
        EnsureColumn("Cicilan_Pembayaran", "JumlahDibayar", "NUMERIC DEFAULT 0");
        EnsureColumn("Cicilan_Pembayaran", "SisaSetelahBayar", "NUMERIC DEFAULT 0");
        EnsureColumn("Cicilan_Pembayaran", "MetodePembayaran", "TEXT DEFAULT 'Cash'");
        EnsureColumn("Cicilan_Pembayaran", "Catatan", "TEXT DEFAULT ''");
        EnsureColumn("Cicilan_Pembayaran", "UserID", "INTEGER DEFAULT 1");
        EnsureColumn("Cicilan_Pembayaran", "CreatedDate", "TEXT DEFAULT CURRENT_TIMESTAMP");

        // Stok_History column auto-patch (tabel = "Stok_History" sesuai entity [Table("Stok_History")])
        EnsureColumn("Stok_History", "ItemID", "INTEGER DEFAULT 0");
        EnsureColumn("Stok_History", "TanggalTransaksi", "TEXT DEFAULT CURRENT_TIMESTAMP");
        EnsureColumn("Stok_History", "TipeTransaksi", "TEXT DEFAULT 'In'");
        EnsureColumn("Stok_History", "Qty", "INTEGER DEFAULT 0");
        EnsureColumn("Stok_History", "QtyBefore", "INTEGER DEFAULT 0");
        EnsureColumn("Stok_History", "QtyAfter", "INTEGER DEFAULT 0");
        EnsureColumn("Stok_History", "Keterangan", "TEXT DEFAULT ''");
        EnsureColumn("Stok_History", "UserID", "INTEGER DEFAULT 1");

        connection.Close();
    }
    catch (Exception ex) { Console.WriteLine($"[KasirApp] Auto-patch schema error: {ex.Message}"); }
}

// Configure HTTP request pipeline
if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

// app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

app.UseAuthentication();
app.UseAuthorization();

app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Dashboard}/{action=Index}/{id?}");

    app.Run();
}
catch (Exception ex)
{
    var logPath = Path.Combine(AppContext.BaseDirectory, "startup_error.log");
    File.WriteAllText(logPath, $"[{DateTime.Now}] CRITICAL STARTUP ERROR:\n{ex}\n");
    Console.WriteLine($"[KasirApp] CRITICAL STARTUP ERROR: {ex.Message}");
    throw;
}
