using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using KasirApp.Web.Services;

namespace KasirApp.Web.Controllers
{
    /// <summary>
    /// Controller untuk pengaturan printer ESC/POS.
    /// Semua endpoint khusus Admin, kecuali yang disebutkan sebaliknya.
    /// </summary>
    [Authorize]
    public class PrinterController : Controller
    {
        private readonly PrinterSettingsService _settingsService;
        private readonly RawPrinterService _printerService;
        private readonly ReceiptBuilder _receiptBuilder;

        public PrinterController(
            PrinterSettingsService settingsService,
            RawPrinterService printerService,
            ReceiptBuilder receiptBuilder)
        {
            _settingsService = settingsService;
            _printerService = printerService;
            _receiptBuilder = receiptBuilder;
        }

        /// <summary>
        /// GET /Printer/Devices — daftar printer Windows dan port COM.
        /// </summary>
        [HttpGet]
        public IActionResult Devices()
        {
            var settings = _settingsService.Get();
            var portDetails = _printerService.GetComPortDetails();
            return Json(new
            {
                success = true,
                settings = new
                {
                    mode = settings.Mode,
                    comPort = settings.ComPort,
                    windowsPrinterName = settings.WindowsPrinterName,
                    columns = settings.Columns,
                    printLogo = settings.PrintLogo,
                    hasCutter = settings.HasCutter,
                    autoPrint = settings.AutoPrint,
                    printBarcode = settings.PrintBarcode
                },
                comPorts = portDetails.Select(p => p.Port).ToArray(),
                comPortDetails = portDetails,
                windowsPrinters = _printerService.GetWindowsPrinters()
            });
        }

        /// <summary>
        /// POST /Printer/Save — simpan pengaturan printer.
        /// </summary>
        [HttpPost]
        public IActionResult Save([FromBody] PrinterSettingsModel model)
        {
            try
            {
                if (model == null)
                    return Json(new { success = false, message = "Data pengaturan tidak valid." });

                // Validasi
                if (model.Mode != "COM" && model.Mode != "Windows")
                    model.Mode = "COM";
                if (model.Columns != 32 && model.Columns != 48)
                    model.Columns = 32;

                _settingsService.Save(model);

                // Reset koneksi port cache agar pengaturan baru langsung aktif
                _printerService.ResetConnection();

                return Json(new { success = true, message = "Pengaturan printer berhasil disimpan." });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = "Gagal menyimpan pengaturan: " + ex.Message });
            }
        }

        /// <summary>
        /// POST /Printer/Test — cetak struk tes pendek.
        /// </summary>
        [HttpPost]
        public async Task<IActionResult> Test()
        {
            try
            {
                var settings = _settingsService.Get();
                var data = _receiptBuilder.BuildTestReceipt(settings);
                await _printerService.SendAsync(data, settings);

                return Json(new { success = true, message = "Tes cetak berhasil terkirim ke printer." });
            }
            catch (Exception ex)
            {
                return Json(new { success = false, message = ex.Message });
            }
        }
    }
}
