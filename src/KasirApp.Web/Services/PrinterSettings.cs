using System.Text.Json;
using System.Text.Json.Serialization;

namespace KasirApp.Web.Services
{
    /// <summary>
    /// Pengaturan printer thermal ESC/POS.
    /// Disimpan di printer-settings.json di ContentRootPath (tempat yang sama dengan KasirDB.db).
    /// </summary>
    public class PrinterSettingsModel
    {
        /// <summary>"COM" untuk Bluetooth/Port COM, "Windows" untuk Printer Windows (winspool RAW).</summary>
        [JsonPropertyName("mode")]
        public string Mode { get; set; } = "COM";

        /// <summary>Nama printer Windows (misal "POS-58").</summary>
        [JsonPropertyName("windowsPrinterName")]
        public string WindowsPrinterName { get; set; } = "";

        /// <summary>Port COM (misal "COM5").</summary>
        [JsonPropertyName("comPort")]
        public string ComPort { get; set; } = "";

        /// <summary>Lebar kolom: 32 (58mm) atau 48 (80mm).</summary>
        [JsonPropertyName("columns")]
        public int Columns { get; set; } = 32;

        /// <summary>Cetak logo di atas nama toko.</summary>
        [JsonPropertyName("printLogo")]
        public bool PrintLogo { get; set; } = true;

        /// <summary>Printer punya pemotong otomatis.</summary>
        [JsonPropertyName("hasCutter")]
        public bool HasCutter { get; set; } = false;

        /// <summary>Cetak otomatis setelah bayar berhasil.</summary>
        [JsonPropertyName("autoPrint")]
        public bool AutoPrint { get; set; } = false;

        /// <summary>Cetak barcode nota (Code128) di bawah struk. Default nonaktif.</summary>
        [JsonPropertyName("printBarcode")]
        public bool PrintBarcode { get; set; } = false;
    }

    /// <summary>
    /// Service untuk load/save pengaturan printer.
    /// Singleton agar hanya ada satu instance yang membaca/menulis file.
    /// </summary>
    public class PrinterSettingsService
    {
        private readonly string _filePath;
        private readonly object _lock = new();
        private PrinterSettingsModel _cached;

        private static readonly JsonSerializerOptions _jsonOpts = new()
        {
            WriteIndented = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase
        };

        public PrinterSettingsService(IWebHostEnvironment env)
        {
            _filePath = Path.Combine(env.ContentRootPath, "printer-settings.json");
            _cached = LoadFromDisk();
        }

        public PrinterSettingsModel Get()
        {
            lock (_lock)
            {
                return _cached;
            }
        }

        public void Save(PrinterSettingsModel settings)
        {
            lock (_lock)
            {
                _cached = settings;
                var json = JsonSerializer.Serialize(settings, _jsonOpts);
                File.WriteAllText(_filePath, json);
            }
        }

        private PrinterSettingsModel LoadFromDisk()
        {
            try
            {
                if (File.Exists(_filePath))
                {
                    var json = File.ReadAllText(_filePath);
                    var model = JsonSerializer.Deserialize<PrinterSettingsModel>(json, _jsonOpts);
                    if (model != null) return model;
                }
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[PrinterSettings] Gagal membaca printer-settings.json: {ex.Message}");
            }
            return new PrinterSettingsModel(); // defaults
        }
    }
}
