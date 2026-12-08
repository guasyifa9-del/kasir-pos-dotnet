using System.Runtime.InteropServices;

namespace KasirApp.Web.Services
{
    /// <summary>
    /// Mengirim byte mentah ke printer thermal.
    /// Dua mode: Bluetooth/COM Port (SerialPort) dan Printer Windows (winspool.drv RAW).
    /// SemaphoreSlim mencegah dua permintaan cetak berebut printer yang sama.
    /// Semua kode Windows-specific dibungkus OperatingSystem.IsWindows().
    /// </summary>
    public class ComPortDetail
    {
        public string Port { get; set; } = "";
        public string Description { get; set; } = "";
        public bool IsBluetooth { get; set; }
        public bool IsOutgoing { get; set; }
        public bool IsRpp02n { get; set; }
    }

    /// <summary>
    /// Mengirim byte mentah ke printer thermal.
    /// Dua mode: Bluetooth/COM Port (SerialPort) dan Printer Windows (winspool.drv RAW).
    /// SemaphoreSlim mencegah dua permintaan cetak berebut printer yang sama.
    /// Semua kode Windows-specific dibungkus OperatingSystem.IsWindows().
    /// </summary>
    public class RawPrinterService : IDisposable
    {
        private readonly SemaphoreSlim _printLock = new(1, 1);

        // Keepalive connection pool untuk port Bluetooth COM
        private System.IO.Ports.SerialPort? _cachedPort = null;
        private string? _cachedPortName = null;
        private CancellationTokenSource? _idleCts = null;
        private readonly TimeSpan _idleTimeout = TimeSpan.FromSeconds(60);

        /// <summary>
        /// Kirim data ke printer. Thread-safe — antrian satu-satu.
        /// </summary>
        public async Task SendAsync(byte[] data, PrinterSettingsModel settings)
        {
            await _printLock.WaitAsync();
            try
            {
                if (settings.Mode == "COM")
                {
                    await SendViaComPortAsync(data, settings.ComPort);
                }
                else
                {
                    SendViaWindowsPrinter(data, settings.WindowsPrinterName);
                }
            }
            finally
            {
                _printLock.Release();
            }
        }

        /// <summary>
        /// Reset koneksi COM yang sedang di-cache (misal saat port diganti di pengaturan).
        /// </summary>
        public void ResetConnection()
        {
            _printLock.Wait();
            try
            {
                CloseCachedPortInternal();
            }
            finally
            {
                _printLock.Release();
            }
        }

        /// <summary>Daftar port COM yang tersedia (nama port murni untuk backward compatibility).</summary>
        public string[] GetComPorts()
        {
            return GetComPortDetails().Select(p => p.Port).ToArray();
        }

        /// <summary>
        /// Daftar port COM lengkap dengan informasi Bluetooth, arah (Outgoing/Incoming), dan rekomendasi RPP02N.
        /// </summary>
        public List<ComPortDetail> GetComPortDetails()
        {
            var result = new Dictionary<string, ComPortDetail>(StringComparer.OrdinalIgnoreCase);

            if (!OperatingSystem.IsWindows()) return result.Values.ToList();

            // 1. Ambil dari SerialPort.GetPortNames() dasar
            try
            {
                foreach (var port in System.IO.Ports.SerialPort.GetPortNames())
                {
                    var cleanPort = CleanPortName(port);
                    if (!string.IsNullOrEmpty(cleanPort) && !result.ContainsKey(cleanPort))
                    {
                        result[cleanPort] = new ComPortDetail
                        {
                            Port = cleanPort,
                            Description = $"{cleanPort} (Serial Port)"
                        };
                    }
                }
            }
            catch { }

            // 2. Lookup nama perangkat Bluetooth dari Registry (MAC Address -> Device Name)
            var btDeviceNames = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            try
            {
                using var bthParams = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\BTHPORT\Parameters\Devices");
                if (bthParams != null)
                {
                    foreach (var subName in bthParams.GetSubKeyNames())
                    {
                        using var devKey = bthParams.OpenSubKey(subName);
                        if (devKey != null)
                        {
                            if (devKey.GetValue("Name") is byte[] nameBytes && nameBytes.Length > 0)
                            {
                                var name = System.Text.Encoding.UTF8.GetString(nameBytes).Trim('\0', ' ', '\r', '\n');
                                if (!string.IsNullOrEmpty(name))
                                {
                                    btDeviceNames[subName] = name;
                                }
                            }
                        }
                    }
                }
            }
            catch { }

            // 3. Scan HKLM\HARDWARE\DEVICEMAP\SERIALCOMM
            try
            {
                using var serialComm = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"HARDWARE\DEVICEMAP\SERIALCOMM");
                if (serialComm != null)
                {
                    foreach (var valName in serialComm.GetValueNames())
                    {
                        var val = serialComm.GetValue(valName)?.ToString();
                        var cleanPort = CleanPortName(val);
                        if (!string.IsNullOrEmpty(cleanPort) && !result.ContainsKey(cleanPort))
                        {
                            result[cleanPort] = new ComPortDetail
                            {
                                Port = cleanPort,
                                Description = $"{cleanPort} (Serial Port)"
                            };
                        }
                    }
                }
            }
            catch { }

            // 4. Scan BTHENUM untuk Port Serial Bluetooth SPP (RPP02N / Outgoing / Incoming)
            try
            {
                using var bthEnum = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Enum\BTHENUM");
                if (bthEnum != null)
                {
                    ScanBthEnum(bthEnum, result, btDeviceNames);
                }
            }
            catch { }

            // 5. Scan Class Ports GUID {4d36e978-e325-11ce-bfc1-08002be10318}
            try
            {
                using var portsClass = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Control\Class\{4d36e978-e325-11ce-bfc1-08002be10318}");
                if (portsClass != null)
                {
                    foreach (var sub in portsClass.GetSubKeyNames())
                    {
                        using var subKey = portsClass.OpenSubKey(sub);
                        if (subKey == null) continue;

                        string? portName = null;
                        using (var devParams = subKey.OpenSubKey("Device Parameters"))
                        {
                            portName = devParams?.GetValue("PortName")?.ToString();
                        }

                        if (string.IsNullOrEmpty(portName))
                        {
                            var friendly = subKey.GetValue("FriendlyName")?.ToString() ?? "";
                            var match = System.Text.RegularExpressions.Regex.Match(friendly, @"\((COM\d+)\)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
                            if (match.Success) portName = match.Groups[1].Value;
                        }

                        var cleanPort = CleanPortName(portName);
                        if (!string.IsNullOrEmpty(cleanPort) && !result.ContainsKey(cleanPort))
                        {
                            var desc = subKey.GetValue("DriverDesc")?.ToString();
                            if (string.IsNullOrWhiteSpace(desc))
                                desc = subKey.GetValue("FriendlyName")?.ToString() ?? "Serial Port";

                            result[cleanPort] = new ComPortDetail
                            {
                                Port = cleanPort,
                                Description = $"{cleanPort} — {desc}"
                            };
                        }
                    }
                }
            }
            catch { }

            // Urutkan:
            // 1. Port RPP02N Outgoing paling atas (prioritas utama)
            // 2. Port Bluetooth Outgoing lainnya
            // 3. Port serial biasa / USB
            // 4. Port Bluetooth Incoming (posisi terakhir)
            // Dalam kategori yang sama, urutkan nomor COM secara natural (COM1, COM2, COM3...)
            return result.Values
                .OrderByDescending(p => p.IsRpp02n && p.IsOutgoing)
                .ThenByDescending(p => p.IsOutgoing)
                .ThenByDescending(p => !p.IsBluetooth)
                .ThenBy(p => ExtractPortNumber(p.Port))
                .ToList();
        }

        [System.Runtime.Versioning.SupportedOSPlatform("windows")]
        private static void ScanBthEnum(Microsoft.Win32.RegistryKey root, Dictionary<string, ComPortDetail> result, Dictionary<string, string> btDeviceNames)
        {
            foreach (var subName in root.GetSubKeyNames())
            {
                using var subKey = root.OpenSubKey(subName);
                if (subKey == null) continue;

                foreach (var childName in subKey.GetSubKeyNames())
                {
                    using var childKey = subKey.OpenSubKey(childName);
                    if (childKey == null) continue;

                    using var devParams = childKey.OpenSubKey("Device Parameters");
                    if (devParams == null) continue;

                    var portName = devParams.GetValue("PortName")?.ToString();
                    var cleanPort = CleanPortName(portName);
                    if (string.IsNullOrEmpty(cleanPort)) continue;

                    var uniqueId = devParams.GetValue("Bluetooth_UniqueID")?.ToString() ?? "";
                    var friendlyName = childKey.GetValue("FriendlyName")?.ToString();
                    var deviceDesc = childKey.GetValue("DeviceDesc")?.ToString();

                    // Port Masuk (Incoming) cirinya memiliki MAC address local/000000000000 atau LOCALMFG
                    bool isIncoming = uniqueId.Contains("000000000000", StringComparison.OrdinalIgnoreCase)
                                   || subName.Contains("LOCALMFG&0000", StringComparison.OrdinalIgnoreCase);
                    bool isOutgoing = !isIncoming && !string.IsNullOrEmpty(uniqueId);

                    // Cocokkan nama perangkat target dari MAC address
                    string targetDeviceName = "";
                    foreach (var kvp in btDeviceNames)
                    {
                        if (uniqueId.Contains(kvp.Key, StringComparison.OrdinalIgnoreCase))
                        {
                            targetDeviceName = kvp.Value;
                            break;
                        }
                    }

                    // Deteksi apakah perangkat adalah RPP02N atau HS_SPP
                    bool isRpp = false;
                    if (!string.IsNullOrEmpty(targetDeviceName) && targetDeviceName.Contains("RPP02N", StringComparison.OrdinalIgnoreCase))
                        isRpp = true;
                    if (!string.IsNullOrEmpty(friendlyName) && (friendlyName.Contains("RPP02N", StringComparison.OrdinalIgnoreCase) || friendlyName.Contains("HS_SPP", StringComparison.OrdinalIgnoreCase)))
                        isRpp = true;
                    if (!string.IsNullOrEmpty(deviceDesc) && (deviceDesc.Contains("RPP02N", StringComparison.OrdinalIgnoreCase) || deviceDesc.Contains("HS_SPP", StringComparison.OrdinalIgnoreCase)))
                        isRpp = true;

                    string displayDesc;
                    if (isRpp && isOutgoing)
                    {
                        displayDesc = $"{cleanPort} — RPP02N 'HS_SPP' (Bluetooth Outgoing - Disarankan)";
                    }
                    else if (isOutgoing)
                    {
                        var devLabel = !string.IsNullOrEmpty(targetDeviceName) ? targetDeviceName : "Bluetooth Device";
                        displayDesc = $"{cleanPort} — {devLabel} (Bluetooth Outgoing)";
                    }
                    else if (isIncoming)
                    {
                        displayDesc = $"{cleanPort} — Port Masuk (Bluetooth Incoming - Jangan Digunakan)";
                    }
                    else
                    {
                        displayDesc = $"{cleanPort} — Bluetooth Serial Port";
                    }

                    result[cleanPort] = new ComPortDetail
                    {
                        Port = cleanPort,
                        Description = displayDesc,
                        IsBluetooth = true,
                        IsOutgoing = isOutgoing,
                        IsRpp02n = isRpp
                    };
                }
            }
        }

        private static string CleanPortName(string? port)
        {
            if (string.IsNullOrWhiteSpace(port)) return "";
            var trimmed = port.Trim();
            var match = System.Text.RegularExpressions.Regex.Match(trimmed, @"^(COM\d+)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
            return match.Success ? match.Groups[1].Value.ToUpper() : "";
        }

        private static int ExtractPortNumber(string port)
        {
            var match = System.Text.RegularExpressions.Regex.Match(port, @"\d+");
            return match.Success && int.TryParse(match.Value, out var n) ? n : 9999;
        }

        /// <summary>Daftar nama printer Windows yang terpasang.</summary>
        public string[] GetWindowsPrinters()
        {
            if (!OperatingSystem.IsWindows()) return [];
            try
            {
                return GetInstalledPrinters();
            }
            catch
            {
                return [];
            }
        }

        // ========== COM Port (Bluetooth) ==========
        private async Task SendViaComPortAsync(byte[] data, string portName)
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("Cetak via COM Port hanya tersedia di Windows.");

            var cleanPort = CleanPortName(portName);
            if (string.IsNullOrWhiteSpace(cleanPort))
                throw new InvalidOperationException("Port COM belum diatur. Buka Pengaturan Printer dan pilih port COM yang sesuai.");

            // 1. Coba gunakan port koneksi yang sedang aktif / di-cache
            bool isPortReusable = false;
            try
            {
                isPortReusable = _cachedPort != null && _cachedPort.IsOpen && string.Equals(_cachedPortName, cleanPort, StringComparison.OrdinalIgnoreCase);
            }
            catch
            {
                isPortReusable = false;
            }

            if (isPortReusable && _cachedPort != null)
            {
                try
                {
                    CancelIdleTimer();
                    await WriteDataChunksAsync(_cachedPort, data);
                    ScheduleIdleTimer();
                    return; // Berhasil menggunakan koneksi aktif tanpa jeda pembukaan ulang
                }
                catch
                {
                    // Jika penulisan pada koneksi cache gagal (misal printer sempat mati/terputus),
                    // bersihkan port dan lakukan sambungan ulang baru di bawah.
                    CloseCachedPortInternal();
                }
            }

            // 2. Buat koneksi baru jika belum ada atau koneksi sebelumnya terputus
            CloseCachedPortInternal();

            const int maxRetry = 2;
            const int retryDelayMs = 300;
            Exception? lastEx = null;

            for (int attempt = 1; attempt <= maxRetry; attempt++)
            {
                System.IO.Ports.SerialPort? port = null;
                try
                {
                    port = new System.IO.Ports.SerialPort(cleanPort, 9600)
                    {
                        WriteTimeout = 5000,
                        ReadTimeout = 2000,
                        ReadBufferSize = 4096,
                        WriteBufferSize = 4096,
                        DtrEnable = true, // Sangat krusial untuk Bluetooth SPP agar modem mengaktifkan RTC/RTR
                        RtsEnable = true  // Mengaktifkan aliran data hardware RTS ke printer
                    };

                    port.Open();
                    try { port.DiscardInBuffer(); } catch { }
                    try { port.DiscardOutBuffer(); } catch { }

                    // Jeda sejenak 50ms agar mikrokontroler UART printer RPP02N siap menerima command ESC/POS
                    await Task.Delay(50);

                    await WriteDataChunksAsync(port, data);

                    // Simpan port ke cache agar pencetakan berikutnya langsung instan
                    _cachedPort = port;
                    _cachedPortName = cleanPort;
                    ScheduleIdleTimer();
                    return; // Sukses
                }
                catch (UnauthorizedAccessException uex)
                {
                    port?.Dispose();
                    lastEx = new InvalidOperationException(
                        $"Port {cleanPort} sedang digunakan oleh aplikasi lain atau belum dilepas oleh Windows. " +
                        $"Tutup aplikasi lain yang mengakses port ini atau tunggu beberapa saat.", uex);
                    if (attempt < maxRetry) await Task.Delay(retryDelayMs);
                }
                catch (System.IO.IOException ioex)
                {
                    port?.Dispose();
                    lastEx = new InvalidOperationException(
                        $"Gagal menghubungkan ke port {cleanPort}. " +
                        $"Pastikan printer RPP02N menyala, berada dalam jangkauan Bluetooth, dan bertipe Outgoing.", ioex);
                    if (attempt < maxRetry) await Task.Delay(retryDelayMs);
                }
                catch (TimeoutException tex)
                {
                    port?.Dispose();
                    lastEx = new InvalidOperationException(
                        $"Waktu koneksi ke printer pada {cleanPort} habis (Timeout). " +
                        $"Pastikan baterai printer cukup dan koneksi Bluetooth aktif.", tex);
                    if (attempt < maxRetry) await Task.Delay(retryDelayMs);
                }
                catch (Exception ex)
                {
                    port?.Dispose();
                    lastEx = ex;
                    if (attempt < maxRetry) await Task.Delay(retryDelayMs);
                }
            }

            throw lastEx ?? new InvalidOperationException($"Gagal menghubungkan ke printer pada port {cleanPort}.");
        }

        private static async Task WriteDataChunksAsync(System.IO.Ports.SerialPort port, byte[] data)
        {
            // Kirim per potongan 512 byte dengan jeda 10ms untuk mencegah buffer overrun pada memori internal RPP02N
            const int chunkSize = 512;
            const int chunkDelayMs = 10;

            for (int offset = 0; offset < data.Length; offset += chunkSize)
            {
                int count = Math.Min(chunkSize, data.Length - offset);
                port.Write(data, offset, count);
                if (offset + count < data.Length)
                    await Task.Delay(chunkDelayMs);
            }

            try
            {
                port.BaseStream?.Flush();
            }
            catch { }
        }

        private void ScheduleIdleTimer()
        {
            CancelIdleTimer();
            _idleCts = new CancellationTokenSource();
            var token = _idleCts.Token;

            _ = Task.Run(async () =>
            {
                try
                {
                    await Task.Delay(_idleTimeout, token);
                    if (!token.IsCancellationRequested)
                    {
                        if (await _printLock.WaitAsync(500))
                        {
                            try
                            {
                                CloseCachedPortInternal();
                            }
                            finally
                            {
                                _printLock.Release();
                            }
                        }
                    }
                }
                catch (OperationCanceledException) { }
                catch { }
            }, token);
        }

        private void CancelIdleTimer()
        {
            try
            {
                _idleCts?.Cancel();
                _idleCts?.Dispose();
            }
            catch { }
            finally
            {
                _idleCts = null;
            }
        }

        private void CloseCachedPortInternal()
        {
            CancelIdleTimer();
            var portToClose = _cachedPort;
            _cachedPort = null;
            _cachedPortName = null;

            if (portToClose != null)
            {
                try
                {
                    if (portToClose.IsOpen)
                    {
                        try { portToClose.BaseStream?.Flush(); } catch { }
                        portToClose.Close();
                    }
                }
                catch { }
                finally
                {
                    try { portToClose.Dispose(); } catch { }
                }
            }
        }

        public void Dispose()
        {
            CloseCachedPortInternal();
            _printLock.Dispose();
        }

        // ========== Windows Printer (winspool.drv RAW) ==========
        private static void SendViaWindowsPrinter(byte[] data, string printerName)
        {
            if (!OperatingSystem.IsWindows())
                throw new PlatformNotSupportedException("Cetak via Printer Windows hanya tersedia di Windows.");

            if (string.IsNullOrWhiteSpace(printerName))
                throw new InvalidOperationException("Nama printer Windows belum diatur. Buka Pengaturan Printer dan pilih printer.");

            if (!RawPrinterHelper.SendBytesToPrinter(printerName, data))
            {
                throw new InvalidOperationException(
                    $"Gagal mengirim data ke printer '{printerName}'. " +
                    "Pastikan printer menyala dan terpasang dengan benar."
                );
            }
        }

        // ========== Daftar Printer Windows via WMI/Registry-free approach ==========
        private static string[] GetInstalledPrinters()
        {
            if (!OperatingSystem.IsWindowsVersionAtLeast(6, 1)) return [];
            try
            {
                // Menggunakan System.Drawing.Printing untuk daftar printer
                var printers = new List<string>();
                foreach (string printer in System.Drawing.Printing.PrinterSettings.InstalledPrinters)
                {
                    printers.Add(printer);
                }
                return printers.ToArray();
            }
            catch
            {
                return [];
            }
        }
    }

    /// <summary>
    /// P/Invoke winspool.drv untuk mengirim byte RAW ke printer Windows.
    /// </summary>
    internal static class RawPrinterHelper
    {
        [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
        private struct DOCINFOW
        {
            [MarshalAs(UnmanagedType.LPWStr)] public string pDocName;
            [MarshalAs(UnmanagedType.LPWStr)] public string? pOutputFile;
            [MarshalAs(UnmanagedType.LPWStr)] public string pDataType;
        }

        [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool OpenPrinter(string pPrinterName, out IntPtr phPrinter, IntPtr pDefault);

        [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool ClosePrinter(IntPtr hPrinter);

        [DllImport("winspool.drv", SetLastError = true, CharSet = CharSet.Unicode)]
        private static extern bool StartDocPrinter(IntPtr hPrinter, int level, ref DOCINFOW pDocInfo);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool EndDocPrinter(IntPtr hPrinter);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool StartPagePrinter(IntPtr hPrinter);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool EndPagePrinter(IntPtr hPrinter);

        [DllImport("winspool.drv", SetLastError = true)]
        private static extern bool WritePrinter(IntPtr hPrinter, IntPtr pBytes, int dwCount, out int dwWritten);

        public static bool SendBytesToPrinter(string printerName, byte[] data)
        {
            if (!OperatingSystem.IsWindows()) return false;

            IntPtr hPrinter = IntPtr.Zero;
            var docInfo = new DOCINFOW
            {
                pDocName = "KasirApp ESC/POS Receipt",
                pOutputFile = null,
                pDataType = "RAW"
            };

            bool success = false;

            if (OpenPrinter(printerName, out hPrinter, IntPtr.Zero))
            {
                if (StartDocPrinter(hPrinter, 1, ref docInfo))
                {
                    if (StartPagePrinter(hPrinter))
                    {
                        IntPtr pUnmanagedBytes = Marshal.AllocCoTaskMem(data.Length);
                        try
                        {
                            Marshal.Copy(data, 0, pUnmanagedBytes, data.Length);
                            success = WritePrinter(hPrinter, pUnmanagedBytes, data.Length, out _);
                        }
                        finally
                        {
                            Marshal.FreeCoTaskMem(pUnmanagedBytes);
                        }
                        EndPagePrinter(hPrinter);
                    }
                    EndDocPrinter(hPrinter);
                }
                ClosePrinter(hPrinter);
            }

            return success;
        }
    }
}
