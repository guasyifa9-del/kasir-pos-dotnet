# KasirApp — Point of Sale & Store Management System (`kasir-pos-dotnet`)

An offline-first Point of Sale (POS), inventory, installment credit, service/assembly, accounting, and ESC/POS thermal receipt printing web application built with **ASP.NET Core MVC (.NET 10)**, **Entity Framework Core**, and **SQLite**.

---

## Project Overview

**KasirApp** is structured using a multi-project **Layered Architecture** (`Common`, `Data`, `Business`, and `Web`) designed for retail stores and mobile/electronics service shops. It runs locally on Windows (with optional LAN Wi-Fi access so cashiers or mobile devices on the same network can access port `5159`) and automatically initializes its SQLite database on first launch without requiring an external database server.

---

## Background

Small-to-medium retail and phone service businesses often juggle disconnected tools for cashier checkout, inventory tracking, customer installment records, repair/assembly jobs, and financial journals. KasirApp unifies these operational workflows into a single local web system that also communicates directly with thermal receipt printers over COM/USB or Windows Spooler.

---

## Project Objectives

- Accelerate cashier checkout with USB/wireless barcode scanner support, `F1` search focus, and live webcam barcode scanning.
- Maintain accurate physical stock and service item records with stock history logs and minimum stock alerts.
- Track customer receivables (*Hutang/Piutang*) and multi-step installment payments (*Cicilan*) with printable receipts.
- Automatically generate accounting journal entries and Profit & Loss (*Laba Rugi*) reports from store activity.
- Support direct raw ESC/POS thermal printing (`32` / `48` columns) with raster logo and barcode printing.

---

## Key Features

### Authentication & Role-Based Access Control
- Cookie-based authentication (`8`-hour session) with `PBKDF2-SHA256` password hashing (`100,000` iterations + cryptographic salt) and automatic re-hashing from legacy SHA-256 (`CryptoUtil`).
- Role-based authorization separating **`Admin`** and **`Kasir`** workflows, plus user management (`AccountController`).

### Point of Sale (POS / Kasir)
- Barcode search compatible with plug-and-play USB/wireless infrared scanners, keyboard shortcut (`F1`), and webcam scanning via `html5-qrcode.min.js`.
- Barcode label generation (`jsbarcode.all.min.js`) and support for both physical stock items and service/assembly items.
- Cart management, discount/tax calculation, payment recording, and instant receipt preview (`_StrukPartial.cshtml`).

### Inventory, Suppliers & Stock History
- Full item catalog management (`ItemController`, `InventoryService`) with stock status filtering (`Habis`, `Kritis`, `Sehat`, `Jasa`), warehouse stock tracking (`QtyOnHand`, `QtyAvailable`, `QtyReserved`), and immutable stock movement history (`StockHistory`).
- Supplier management (`SupplierController`) and sales transaction history with void/reprint capabilities (`PenjualanController`).

### Customer Receivables & Installments
- Customer profiles (`CustomerController`) and credit/receivable tracking (`HutangPiutang`).
- Installment payment tracking (`CicilanPembayaran`) with printable payment receipts (`_KwitansiCicilanPartial.cshtml`).

### Service / Assembly, Accounting & Reporting
- Assembly and service order tracking (`PerakitanController`) with dedicated thermal/A4 receipts (`_KwitansiPerakitanPartial.cshtml`).
- Double-entry accounting foundation with Chart of Accounts (`AkunPerkiraan`), automated journals (`Jurnal`), Profit & Loss view (`AkuntansiController`), and interactive dashboard charts via **ApexCharts** (`DashboardController`, `LaporanController`).

### Direct Thermal ESC/POS Printing
- Built-in raw printer engine (`EscPosBuilder`, `RawPrinterService`, `ReceiptBuilder`) supporting **COM/Bluetooth serial ports** (`System.IO.Ports`) and **Windows Printer Spooler** (`winspool`).
- Configurable paper width (`32` or `48` columns), monochrome raster store logo (`System.Drawing.Common`), Code128 receipt barcode, auto-cutter, and auto-print (`PrinterController`).

---

## Application Screenshots

> **Note:** Screenshots have not yet been captured into `docs/screenshots/`. Once captured from a running local instance, place `.png` files in `docs/screenshots/` and embed them here.

---

## Technology Stack

| Layer | Technology |
|---|---|
| **Framework** | ASP.NET Core MVC (`.NET 10.0`) |
| **Language** | C# (nullable enabled, implicit usings) |
| **ORM & Database** | Entity Framework Core `10.0.11` + SQLite (`Microsoft.EntityFrameworkCore.Sqlite`) |
| **Hardware / Imaging** | `System.IO.Ports` (`10.*`), `System.Drawing.Common` (`9.*`) |
| **Frontend UI** | Bootstrap `5.3.0`, Font Awesome `6.4.0`, Google Fonts (`Inter`), jQuery |
| **Charts & Barcodes** | ApexCharts, `html5-qrcode.min.js`, `jsbarcode.all.min.js` |
| **Local Launchers** | Windows Batch (`.bat`), VBScript (`.vbs`), PowerShell (`Launch_App.ps1`) |

---

## System Architecture

```text
kasir-pos-dotnet/
├── KasirApp.sln / .slnx               # Visual Studio / .NET Solution files
├── Jalankan_Kasir.bat / .vbs          # Local Windows launcher scripts
├── Kasir_Cell_App.bat                 # Desktop shortcut & Edge app-mode launcher
├── Launch_App.ps1                     # Self-hosted startup script (port 5159)
├── Matikan_Kasir.bat                  # Stop local server script
├── Izinkan_Akses_HP_LAN.bat           # Windows Firewall rule helper for LAN access
└── src/
    ├── KasirApp.Common/               # Constants, enums, custom exceptions, CryptoUtil & FormatUtil
    ├── KasirApp.Data/                 # AppDbContext, 16 EF Core entities, Repository & UnitOfWork
    ├── KasirApp.Business/             # DTOs & business services (Auth, Sales, Inventory, Assembly, Accounting, Reports)
    └── KasirApp.Web/                  # ASP.NET Core MVC controllers, Razor views, ESC/POS services & wwwroot assets
```

---

## Database Structure

`AppDbContext` manages **16 SQLite tables** (auto-created and seeded via `dbContext.Database.EnsureCreated()` in [`Program.cs`](src/KasirApp.Web/Program.cs)):

- **Core & Master:** `Users`, `Master_Item`, `Stok`, `Stok_History`, `Pelanggan`, `Supplier`
- **Transactions:** `Transaksi_Penjualan`, `Detail_Penjualan`, `Perakitan`, `Detail_Perakitan`
- **Credit & Accounting:** `Hutang_Piutang`, `Cicilan_Pembayaran`, `Pembayaran`, `Akun_Perkiraan`, `Jurnal`
- **Audit:** `Audit_Log`

---

## Installation Guide

### Prerequisites
- [.NET 10 SDK](https://dotnet.microsoft.com/download) (`net10.0`)
- Windows OS *(optional: required only for `.bat`/`.ps1` launchers and Windows Spooler/COM thermal printing)*

### Setup Steps

1. **Clone the repository:**
   ```bash
   git clone https://github.com/guasyifa9-del/kasir-pos-dotnet.git
   cd kasir-pos-dotnet
   ```

2. **Restore dependencies and build the solution:**
   ```bash
   dotnet restore KasirApp.sln
   dotnet build KasirApp.sln
   ```

---

## Environment Configuration

Store header details used on receipts and invoices can be customized in [`src/KasirApp.Web/appsettings.json`](src/KasirApp.Web/appsettings.json):

```json
{
  "ConnectionStrings": {
    "DefaultConnection": "Data Source=KasirDB.db;"
  },
  "StoreProfile": {
    "StoreName": "Gaya Cell",
    "Address": "Jl. Contoh No. 123, Kota Demo",
    "Phone": "0812-0000-0000"
  }
}
```

Thermal printer configuration (`mode`, `comPort`, `windowsPrinterName`, `columns`, `printLogo`, `hasCutter`, `autoPrint`, `printBarcode`) is managed through the in-app **Printer Settings** modal and persisted locally to `printer-settings.json` (excluded from Git).

---

## How to Run

### Option 1 — Using .NET CLI
```bash
dotnet run --project src/KasirApp.Web/KasirApp.Web.csproj
```
Then open **`http://localhost:5159`** in your browser.

*(The application binds to `http://0.0.0.0:5159` and automatically creates `KasirDB.db` with initial seed data on first startup.)*

### Option 2 — Using Windows Launcher (Local / Published)
Double-click `Jalankan_Kasir.bat` or `Kasir_Cell_App.bat` (or run `Launch_App.ps1`). To allow devices on the same Wi-Fi LAN to connect to port `5159`, run `Izinkan_Akses_HP_LAN.bat` as Administrator.

### Demo Accounts (Seeded on First Run)
- **Admin:** username `admin` | password `admin123`
- **Cashier:** username `kasir` | password `kasir123`

> **Security Notice:** Immediately change the default `admin` and `kasir` passwords via **Account / User Management** before using the application in a live store environment.

---

## Project Status

- Solution (`KasirApp.sln` — 4 projects) builds cleanly with `dotnet build` (`0` warnings, `0` errors).
- Core POS, inventory, receivables/installments, service/assembly, accounting, and ESC/POS printer modules implemented.
- Screenshots pending addition to `docs/screenshots/`.

---

## Developer Information

- **Developer:** Lutfii (`@guasyifa9-del`)
- **GitHub:** https://github.com/guasyifa9-del
