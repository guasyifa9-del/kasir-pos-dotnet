namespace KasirApp.Common.Constants
{
    public static class ApplicationConstants
    {
        public const string AppName = "KasirApp POS Aksesoris HP & Komputer";
        public const string AppVersion = "1.0.0 Ultimate";
        public const string DefaultWarehouse = "Gudang Utama";
        public const decimal DefaultPPNPercent = 11.0m;
        public const string CurrencySymbol = "Rp";
    }

    public static class ErrorMessages
    {
        public const string ItemNotFound = "Barang/Aksesoris tidak ditemukan.";
        public const string StockInsufficient = "Stok barang tidak mencukupi untuk transaksi ini.";
        public const string InvalidCredentials = "Username atau password salah.";
        public const string UserInactive = "Akun pengguna tidak aktif.";
        public const string CustomerNotFound = "Data pelanggan tidak ditemukan.";
        public const string SupplierNotFound = "Data supplier tidak ditemukan.";
        public const string CreditLimitExceeded = "Batas limit piutang pelanggan telah terlampaui.";
    }
}
