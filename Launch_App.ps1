# Peluncur Mandiri Gaya Cell POS
$ErrorActionPreference = "SilentlyContinue"

Write-Host "========================================================" -ForegroundColor Cyan
Write-Host "             MEMULAI SISTEM GAYA CELL POS               " -ForegroundColor Cyan
Write-Host "========================================================" -ForegroundColor Cyan
Write-Host ""

# 1. Dapatkan direktori script secara absolut
if ($PSScriptRoot) {
    $scriptDir = $PSScriptRoot
} elseif ($MyInvocation.MyCommand.Path) {
    $scriptDir = Split-Path -Parent $MyInvocation.MyCommand.Path
} else {
    $scriptDir = (Get-Location).Path
}
$scriptDir = (Resolve-Path $scriptDir).Path

# 2. Tentukan target eksekusi & working directory
$targetExe = ""
$targetDll = ""
$workDir = $scriptDir
$projPath = Join-Path $scriptDir "src\KasirApp.Web\KasirApp.Web.csproj"

if (Test-Path (Join-Path $scriptDir "KasirApp.Web.exe")) {
    $targetExe = Join-Path $scriptDir "KasirApp.Web.exe"
    $workDir = $scriptDir
} elseif (Test-Path (Join-Path $scriptDir "publish\KasirApp.Web.exe")) {
    $targetExe = Join-Path $scriptDir "publish\KasirApp.Web.exe"
    $workDir = Join-Path $scriptDir "publish"
} elseif (Test-Path (Join-Path $scriptDir "KasirApp.Web.dll")) {
    $targetDll = Join-Path $scriptDir "KasirApp.Web.dll"
    $workDir = $scriptDir
} elseif (Test-Path (Join-Path $scriptDir "publish\KasirApp.Web.dll")) {
    $targetDll = Join-Path $scriptDir "publish\KasirApp.Web.dll"
    $workDir = Join-Path $scriptDir "publish"
}

Write-Host " [*] Lokasi server: $workDir" -ForegroundColor Gray

# 3. Hilangkan blokir Windows (Zone.Identifier) & atribut ReadOnly pada database
Get-ChildItem -Path $workDir -Filter "*.dll" -ErrorAction SilentlyContinue | Unblock-File -ErrorAction SilentlyContinue
Get-ChildItem -Path $workDir -Filter "*.exe" -ErrorAction SilentlyContinue | Unblock-File -ErrorAction SilentlyContinue
$dbPath = Join-Path $workDir "KasirDB.db"
if (Test-Path $dbPath) {
    try { (Get-Item $dbPath).IsReadOnly = $false } catch {}
}

# 4. Fungsi Cek Koneksi Port 5159 secara nyata (Menggunakan IPAddress::Loopback)
function Test-PortListening ($port) {
    try {
        $tcp = New-Object System.Net.Sockets.TcpClient
        $async = $tcp.BeginConnect([System.Net.IPAddress]::Loopback, [int]$port, $null, $null)
        $wait = $async.AsyncWaitHandle.WaitOne(600, $false)
        if (-not $wait) {
            $tcp.Close()
            return $false
        }
        $tcp.EndConnect($async)
        $tcp.Close()
        return $true
    } catch {
        return $false
    }
}

$isListening = Test-PortListening 5159

# Jika port belum siap / tidak merespons:
if (-not $isListening) {
    # Cek apakah proses KasirApp.Web sudah ada (mungkin sedang proses startup awal)
    $running = Get-Process -Name "KasirApp.Web" -ErrorAction SilentlyContinue
    if ($running) {
        Write-Host " [*] Menunggu server yang sedang booting..." -ForegroundColor Yellow
        for ($k = 0; $k -lt 6; $k++) {
            Start-Sleep -Milliseconds 500
            if (Test-PortListening 5159) {
                $isListening = $true
                break
            }
        }
    }

    # Jika masih belum siap, bersihkan proses lama & nyalakan server
    if (-not $isListening) {
        Stop-Process -Name "KasirApp.Web" -Force -ErrorAction SilentlyContinue
        Start-Sleep -Milliseconds 200

        # Bersihkan log error lama
        $stdErr = Join-Path $workDir "server_error.log"
        $stdOut = Join-Path $workDir "server_output.log"
        $startupLog = Join-Path $workDir "startup_error.log"
        Remove-Item $stdErr, $stdOut, $startupLog -Force -ErrorAction SilentlyContinue

        Write-Host " [*] Menyalakan server KasirApp..." -ForegroundColor Yellow

        # Prioritas: EXE Standalone -> DLL Dotnet -> Dotnet Run (Dev)
        if ($targetExe -and (Test-Path $targetExe)) {
            $serverProc = Start-Process -FilePath $targetExe -WorkingDirectory $workDir -RedirectStandardOutput $stdOut -RedirectStandardError $stdErr -PassThru
        } elseif ($targetDll -and (Test-Path $targetDll)) {
            $serverProc = Start-Process -FilePath "dotnet" -ArgumentList "`"$targetDll`"" -WorkingDirectory $workDir -RedirectStandardOutput $stdOut -RedirectStandardError $stdErr -PassThru
        } elseif (Test-Path $projPath) {
            $serverProc = Start-Process -FilePath "dotnet" -ArgumentList "run --project `"$projPath`"" -WorkingDirectory $scriptDir -PassThru
        }
    }
}

# 5. Tunggu hingga server benar-benar SIAP merespons (sampai 15 detik)
$appUrl = "http://127.0.0.1:5159/Account/Login"
$serverReady = $false

Write-Host " [*] Menghubungkan ke port 5159..." -ForegroundColor Yellow

for ($i = 0; $i -lt 30; $i++) {
    if (Test-PortListening 5159) {
        $serverReady = $true
        break
    }

    # Cek apakah proses server tiba-tiba mati / crash
    if ($serverProc -and $serverProc.HasExited) {
        Write-Host " [!] Server berhenti tiba-tiba." -ForegroundColor Red
        break
    }

    Start-Sleep -Milliseconds 500
}

# Jika server tetap tidak merespons, periksa log dan tampilkan pesan yang jelas
if (-not $serverReady) {
    $detailError = ""
    $stdErr = Join-Path $workDir "server_error.log"
    $startupLog = Join-Path $workDir "startup_error.log"

    if (Test-Path $startupLog) {
        $detailError = Get-Content $startupLog -Raw
    } elseif (Test-Path $stdErr) {
        $detailError = Get-Content $stdErr -Raw
    }

    $msg = "Aplikasi Kasir gagal tersambung ke port 5159.`n`n"
    if ($detailError -and $detailError.Trim() -ne "") {
        $msg += "Detail Masalah:`n" + $detailError.Trim() + "`n`n"
    } else {
        $msg += "Kemungkinan penyebab:`n"
        $msg += "1. File diblokir oleh Windows Defender / SmartScreen.`n"
        $msg += "2. Port 5159 sedang dipakai aplikasi lain.`n"
        $msg += "3. Coba klik kanan 'KasirApp.Web.exe' di folder publish lalu pilih 'Run as administrator'.`n`n"
    }
    $msg += "Lokasi folder: $workDir"

    Add-Type -AssemblyName System.Windows.Forms
    [System.Windows.Forms.MessageBox]::Show(
        $msg,
        "Gaya Cell POS - Server Belum Siap",
        [System.Windows.Forms.MessageBoxButtons]::OK,
        [System.Windows.Forms.MessageBoxIcon]::Warning
    )
    exit
}

Write-Host " [OK] Server siap! Membuka layar aplikasi kasir..." -ForegroundColor Green
Start-Sleep -Milliseconds 300

# 6. Buka jendela Desktop App Mandiri (Layar Penuh / Maximized)
$edgePath1 = "${env:ProgramFiles(x86)}\Microsoft\Edge\Application\msedge.exe"
$edgePath2 = "$env:ProgramFiles\Microsoft\Edge\Application\msedge.exe"
$chromePath1 = "$env:ProgramFiles\Google\Chrome\Application\chrome.exe"
$chromePath2 = "${env:ProgramFiles(x86)}\Google\Chrome\Application\chrome.exe"

$appArgs = @("--app=`"$appUrl`"", "--start-maximized")

if (Test-Path $edgePath1) {
    Start-Process -FilePath $edgePath1 -ArgumentList $appArgs
} elseif (Test-Path $edgePath2) {
    Start-Process -FilePath $edgePath2 -ArgumentList $appArgs
} elseif (Test-Path $chromePath1) {
    Start-Process -FilePath $chromePath1 -ArgumentList $appArgs
} elseif (Test-Path $chromePath2) {
    Start-Process -FilePath $chromePath2 -ArgumentList $appArgs
} else {
    Start-Process $appUrl
}

# 7. Paksa jendela agar langsung muncul paling depan di layar & Maximize (Full Screen)
Start-Sleep -Milliseconds 600
try {
    Add-Type -TypeDefinition @"
    using System;
    using System.Runtime.InteropServices;
    public class WinFocus {
        [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr hWnd);
        [DllImport("user32.dll")] public static extern bool ShowWindowAsync(IntPtr hWnd, int nCmdShow);
    }
"@ -ErrorAction SilentlyContinue
    $procs = Get-Process -Name "msedge", "chrome" -ErrorAction SilentlyContinue | Where-Object { $_.MainWindowHandle -ne 0 }
    foreach ($p in $procs) {
        [WinFocus]::ShowWindowAsync($p.MainWindowHandle, 3) # 3 = SW_MAXIMIZE
        [WinFocus]::SetForegroundWindow($p.MainWindowHandle)
    }
} catch {}
