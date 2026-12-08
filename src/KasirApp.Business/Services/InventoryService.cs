using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using KasirApp.Business.DTOs;
using KasirApp.Common.Exceptions;
using KasirApp.Data.Entities;
using KasirApp.Data.Repositories;

namespace KasirApp.Business.Services
{
    public interface IInventoryService
    {
        Task<IEnumerable<ItemDto>> GetAllItemsAsync(string? query = null, string? category = null, int limit = 100000, bool onlyActive = false);
        Task<ItemDto?> GetItemByBarcodeOrSkuAsync(string code, bool onlyActive = false);
        Task<ItemDto> CreateItemAsync(ItemDto dto);
        Task<bool> UpdateItemAsync(ItemDto dto);
        Task<bool> DeleteItemAsync(int itemId);
        Task<bool> ProcessStockOpnameAsync(StockOpnameDto dto);
        Task<IEnumerable<ItemDto>> GetLowStockItemsAsync();
        Task<int> ImportItemsFromCsvAsync(Stream fileStream);
        Task ReconcileCorruptedImportedItemsAsync();
    }

    public class InventoryService : IInventoryService
    {
        private readonly IUnitOfWork _unitOfWork;

        public InventoryService(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public async Task<IEnumerable<ItemDto>> GetAllItemsAsync(string? query = null, string? category = null, int limit = 100000, bool onlyActive = false)
        {
            IEnumerable<Item> items;
            
            if (!string.IsNullOrEmpty(query))
            {
                var qLower = query.Trim().ToLower();
                var words = qLower.Split(' ', StringSplitOptions.RemoveEmptyEntries);

                if (words.Length <= 1)
                {
                    items = await _unitOfWork.Items.FindAsync(i => 
                        (i.ItemName.ToLower().Contains(qLower) || 
                        i.SKU.ToLower().Contains(qLower) || 
                        (i.Barcode != null && i.Barcode.ToLower().Contains(qLower)) ||
                        (i.Brand != null && i.Brand.ToLower().Contains(qLower)) ||
                        (i.Category != null && i.Category.ToLower().Contains(qLower))) &&
                        (!onlyActive || i.Status == "Aktif" || i.Status == "aktif" || string.IsNullOrEmpty(i.Status)));
                }
                else
                {
                    // Multi-kata (urutan bebas): cocokkan semua kata kunci
                    var allActive = await _unitOfWork.Items.FindAsync(i => 
                        (!onlyActive || i.Status == "Aktif" || i.Status == "aktif" || string.IsNullOrEmpty(i.Status)));

                    items = allActive.Where(i =>
                        words.All(w =>
                            (i.ItemName != null && i.ItemName.ToLower().Contains(w)) ||
                            (i.SKU != null && i.SKU.ToLower().Contains(w)) ||
                            (i.Barcode != null && i.Barcode.ToLower().Contains(w)) ||
                            (i.Brand != null && i.Brand.ToLower().Contains(w)) ||
                            (i.Category != null && i.Category.ToLower().Contains(w))
                        )
                    ).ToList();
                }
            }
            else
            {
                if (onlyActive)
                {
                    items = await _unitOfWork.Items.FindAsync(i => i.Status == "Aktif" || i.Status == "aktif" || string.IsNullOrEmpty(i.Status));
                }
                else
                {
                    items = await _unitOfWork.Items.GetAllAsync();
                }
            }

            if (!string.IsNullOrEmpty(category) && category != "Semua")
            {
                items = items.Where(i => i.Category.Equals(category, StringComparison.OrdinalIgnoreCase));
            }

            var limitedItems = items.Take(limit).ToList();
            var result = new List<ItemDto>();

            var itemIds = limitedItems.Select(i => i.ItemID).ToList();
            var allStocks = await _unitOfWork.Stocks.FindAsync(s => itemIds.Contains(s.ItemID));
            var stockLookup = allStocks.GroupBy(s => s.ItemID).ToDictionary(g => g.Key, g => g.Sum(s => s.QtyAvailable));

            foreach (var item in limitedItems)
            {
                int available = stockLookup.TryGetValue(item.ItemID, out var qty) ? qty : 0;
                result.Add(MapToDto(item, available));
            }

            return result;
        }

        public async Task<ItemDto?> GetItemByBarcodeOrSkuAsync(string code, bool onlyActive = false)
        {
            if (string.IsNullOrEmpty(code)) return null;

            var codeTrim = code.Trim().ToLower();
            var items = await _unitOfWork.Items.FindAsync(i => 
                ((i.Barcode != null && i.Barcode.ToLower() == codeTrim) || 
                 (i.SKU != null && i.SKU.ToLower() == codeTrim)) &&
                (!onlyActive || i.Status == "Aktif" || i.Status == "aktif" || string.IsNullOrEmpty(i.Status)));
            var item = items.FirstOrDefault();
            if (item == null) return null;

            var stocks = await _unitOfWork.Stocks.FindAsync(s => s.ItemID == item.ItemID);
            return MapToDto(item, stocks.Sum(s => s.QtyAvailable));
        }

        public async Task<ItemDto> CreateItemAsync(ItemDto dto)
        {
            string sku = string.IsNullOrWhiteSpace(dto.SKU) ? $"ACC-{DateTime.Now:yyyyMMddHHmmss}-{Random.Shared.Next(1000, 9999)}" : dto.SKU.Trim();
            
            // Ensure unique SKU
            var existingSku = await _unitOfWork.Items.FindAsync(i => i.SKU.ToLower() == sku.ToLower());
            if (existingSku.Any())
            {
                if (!string.IsNullOrWhiteSpace(dto.SKU))
                    throw new ValidationException($"SKU '{dto.SKU}' sudah digunakan oleh item lain.");
                sku = $"{sku}-{Random.Shared.Next(10, 99)}";
            }

            string barcode = string.IsNullOrWhiteSpace(dto.Barcode) ? sku : dto.Barcode.Trim();
            var existingBarcode = await _unitOfWork.Items.FindAsync(i => i.Barcode.ToLower() == barcode.ToLower());
            if (existingBarcode.Any() && !string.IsNullOrWhiteSpace(dto.Barcode) && dto.Barcode.Trim() != sku)
            {
                throw new ValidationException($"Barcode '{dto.Barcode}' sudah digunakan oleh item lain.");
            }

            string category = string.IsNullOrWhiteSpace(dto.Category) ? "Aksesoris HP" : dto.Category.Trim();
            string itemName = string.IsNullOrWhiteSpace(dto.ItemName) ? "Item Baru" : dto.ItemName.Trim();

            var dummyDto = new ItemDto { ItemType = dto.ItemType, Category = category };
            bool isPhysical = dummyDto.IsPhysicalStock;

            var item = new Item
            {
                SKU = sku,
                ItemName = itemName,
                Description = string.Empty,
                Category = category,
                Brand = dto.Brand?.Trim() ?? string.Empty,
                PriceBuy = dto.PriceBuy,
                PriceSell = dto.PriceSell,
                MinStock = isPhysical ? (dto.MinStock <= 0 ? 5 : dto.MinStock) : 0,
                Barcode = barcode,
                ItemType = string.IsNullOrWhiteSpace(dto.ItemType) ? "Barang" : dto.ItemType,
                PhotoPath = dto.PhotoPath ?? string.Empty,
                Status = "Aktif",
                CreatedDate = DateTime.Now
            };

            await _unitOfWork.Items.AddAsync(item);
            await _unitOfWork.CompleteAsync();

            int initialStockQty = isPhysical ? dto.StockAvailable : 0;

            // Initial Stock
            var stock = new Stock
            {
                ItemID = item.ItemID,
                Warehouse = "Gudang Utama",
                QtyOnHand = initialStockQty,
                QtyAvailable = initialStockQty,
                LastCountDate = DateTime.Now
            };
            await _unitOfWork.Stocks.AddAsync(stock);
            await _unitOfWork.CompleteAsync();

            return MapToDto(item, initialStockQty);
        }

        public async Task<bool> UpdateItemAsync(ItemDto dto)
        {
            var item = await _unitOfWork.Items.GetByIdAsync(dto.ItemID);
            if (item == null) throw new NotFoundException("Barang tidak ditemukan.");

            // Check SKU uniqueness
            if (!string.IsNullOrWhiteSpace(dto.SKU) && !dto.SKU.Equals(item.SKU, StringComparison.OrdinalIgnoreCase))
            {
                var dupSku = await _unitOfWork.Items.FindAsync(i => i.ItemID != dto.ItemID && i.SKU.ToLower() == dto.SKU.Trim().ToLower());
                if (dupSku.Any()) throw new ValidationException($"SKU '{dto.SKU}' sudah digunakan oleh item lain.");
            }

            // Check Barcode uniqueness
            if (!string.IsNullOrWhiteSpace(dto.Barcode) && !dto.Barcode.Equals(item.Barcode, StringComparison.OrdinalIgnoreCase))
            {
                var dupBc = await _unitOfWork.Items.FindAsync(i => i.ItemID != dto.ItemID && i.Barcode.ToLower() == dto.Barcode.Trim().ToLower());
                if (dupBc.Any()) throw new ValidationException($"Barcode '{dto.Barcode}' sudah digunakan oleh item lain.");
            }

            bool isPhysical = dto.IsPhysicalStock;

            item.SKU = dto.SKU;
            item.ItemName = dto.ItemName;
            item.Category = dto.Category;
            item.Brand = dto.Brand;
            item.PriceBuy = dto.PriceBuy;
            item.PriceSell = dto.PriceSell;
            item.MinStock = isPhysical ? dto.MinStock : 0;
            item.Barcode = dto.Barcode;
            item.ItemType = dto.ItemType;
            item.PhotoPath = dto.PhotoPath ?? item.PhotoPath ?? string.Empty;
            item.Status = dto.Status;

            _unitOfWork.Items.Update(item);

            if (isPhysical)
            {
                // Synchronize Stock quantity and log StockHistory audit trail if stock changed
                var stocks = await _unitOfWork.Stocks.FindAsync(s => s.ItemID == dto.ItemID && s.Warehouse == "Gudang Utama");
                var stock = stocks.FirstOrDefault();
                if (stock != null)
                {
                    int oldQty = stock.QtyOnHand;
                    int newQty = dto.StockAvailable;
                    if (oldQty != newQty)
                    {
                        stock.QtyOnHand = newQty;
                        stock.QtyAvailable = newQty - stock.QtyReserved;
                        _unitOfWork.Stocks.Update(stock);

                        var history = new StockHistory
                        {
                            ItemID = dto.ItemID,
                            TanggalTransaksi = DateTime.Now,
                            TipeTransaksi = "Adjustment",
                            Qty = Math.Abs(newQty - oldQty),
                            QtyBefore = oldQty,
                            QtyAfter = newQty,
                            Keterangan = $"Penyesuaian stok via Edit Barang dari {oldQty} ke {newQty}",
                            UserID = 1
                        };
                        await _unitOfWork.StockHistories.AddAsync(history);
                    }
                }
                else
                {
                    stock = new Stock { ItemID = dto.ItemID, Warehouse = "Gudang Utama", QtyOnHand = dto.StockAvailable, QtyAvailable = dto.StockAvailable };
                    await _unitOfWork.Stocks.AddAsync(stock);

                    var history = new StockHistory
                    {
                        ItemID = dto.ItemID,
                        TanggalTransaksi = DateTime.Now,
                        TipeTransaksi = "In",
                        Qty = dto.StockAvailable,
                        QtyBefore = 0,
                        QtyAfter = dto.StockAvailable,
                        Keterangan = "Inisialisasi stok awal via Edit Barang",
                        UserID = 1
                    };
                    await _unitOfWork.StockHistories.AddAsync(history);
                }
            }

            await _unitOfWork.CompleteAsync();
            return true;
        }

        public async Task<bool> DeleteItemAsync(int itemId)
        {
            var item = await _unitOfWork.Items.GetByIdAsync(itemId);
            if (item == null) return false;

            // Check if item was used in historical sales or assemblies
            var hasSales = (await _unitOfWork.SaleDetails.FindAsync(d => d.ItemID == itemId)).Any();
            var hasAssemblies = (await _unitOfWork.DetailPerakitans.FindAsync(d => d.ItemBahanID == itemId)).Any();

            if (hasSales || hasAssemblies)
            {
                // Soft delete to protect historical transaction integrity
                item.Status = "Nonaktif";
                _unitOfWork.Items.Update(item);
                await _unitOfWork.CompleteAsync();
                return true;
            }

            using var transaction = await _unitOfWork.BeginTransactionAsync();
            try
            {
                var histories = await _unitOfWork.StockHistories.FindAsync(h => h.ItemID == itemId);
                foreach (var h in histories) _unitOfWork.StockHistories.Remove(h);

                var stocks = await _unitOfWork.Stocks.FindAsync(s => s.ItemID == itemId);
                foreach (var s in stocks) _unitOfWork.Stocks.Remove(s);

                _unitOfWork.Items.Remove(item);
                await _unitOfWork.CompleteAsync();
                await transaction.CommitAsync();
                return true;
            }
            catch
            {
                await transaction.RollbackAsync();
                throw;
            }
        }

        public async Task<bool> ProcessStockOpnameAsync(StockOpnameDto dto)
        {
            var item = await _unitOfWork.Items.GetByIdAsync(dto.ItemID);
            if (item == null) throw new NotFoundException("Barang tidak ditemukan.");

            var itemDto = MapToDto(item, 0);
            if (!itemDto.IsPhysicalStock)
            {
                throw new ValidationException("Stok opname hanya dapat dilakukan untuk produk yang memiliki stok fisik.");
            }

            var stocks = await _unitOfWork.Stocks.FindAsync(s => s.ItemID == dto.ItemID && s.Warehouse == "Gudang Utama");
            var stock = stocks.FirstOrDefault();
            if (stock == null)
            {
                stock = new Stock { ItemID = dto.ItemID, Warehouse = "Gudang Utama" };
                await _unitOfWork.Stocks.AddAsync(stock);
            }

            int qtyBefore = stock.QtyOnHand;
            int diff = dto.PhysicalQty - qtyBefore;

            stock.QtyOnHand = dto.PhysicalQty;
            stock.QtyAvailable = stock.QtyOnHand - stock.QtyReserved;
            stock.LastCountDate = DateTime.Now;
            _unitOfWork.Stocks.Update(stock);

            // Audit history
            var history = new StockHistory
            {
                ItemID = dto.ItemID,
                TanggalTransaksi = DateTime.Now,
                TipeTransaksi = "Adjustment",
                Qty = Math.Abs(diff),
                QtyBefore = qtyBefore,
                QtyAfter = dto.PhysicalQty,
                Keterangan = $"Stok Opname: {dto.Keterangan} (Selisih: {diff:+0;-0;0})",
                UserID = dto.UserID
            };
            await _unitOfWork.StockHistories.AddAsync(history);

            await _unitOfWork.CompleteAsync();
            return true;
        }

        public async Task<IEnumerable<ItemDto>> GetLowStockItemsAsync()
        {
            var items = (await _unitOfWork.Items.FindAsync(i => i.Status == "Aktif")).ToList();
            var itemIds = items.Select(i => i.ItemID).ToList();
            var allStocks = await _unitOfWork.Stocks.FindAsync(s => itemIds.Contains(s.ItemID));
            var stockLookup = allStocks.GroupBy(s => s.ItemID).ToDictionary(g => g.Key, g => g.Sum(s => s.QtyAvailable));

            var lowStockList = new List<ItemDto>();

            foreach (var item in items)
            {
                int qtyAvail = stockLookup.TryGetValue(item.ItemID, out var qty) ? qty : 0;
                var dto = MapToDto(item, qtyAvail);

                // Exclude Jasa, Layanan, NonInventory, and NonStok from low stock alerts
                if (!dto.IsPhysicalStock) continue;

                if (qtyAvail <= item.MinStock)
                {
                    lowStockList.Add(dto);
                }
            }

            return lowStockList;
        }

        public async Task<int> ImportItemsFromCsvAsync(Stream fileStream)
        {
            using var reader = new StreamReader(fileStream, Encoding.UTF8);
            int count = 0;
            var lines = new List<string>();

            string? rawLine;
            while ((rawLine = await reader.ReadLineAsync()) != null)
            {
                if (!string.IsNullOrWhiteSpace(rawLine))
                    lines.Add(rawLine.Trim());
            }

            if (lines.Count == 0) return 0;

            // Detect separator from first line
            char separator = ',';
            string headerLine = lines[0];
            if (headerLine.Contains(';') && (!headerLine.Contains(',') || headerLine.Split(';').Length > headerLine.Split(',').Length))
                separator = ';';
            else if (headerLine.Contains('\t'))
                separator = '\t';

            var headerParts = headerLine.Split(separator).Select(p => p.Trim().Trim('"').Trim('\'').ToLower()).ToArray();

            // Check if line 0 is a header row
            bool hasHeader = headerParts.Any(h => h.Contains("sku") || h.Contains("barcode") || h.Contains("nama") || h.Contains("item") || h.Contains("harga") || h.Contains("stok") || h.Contains("kategori"));

            int skuIdx = -1, barcodeIdx = -1, nameIdx = -1, categoryIdx = -1, brandIdx = -1;
            int priceBuyIdx = -1, priceSellIdx = -1, stockQtyIdx = -1, minStockIdx = -1, statusIdx = -1, photoPathIdx = -1;

            if (hasHeader)
            {
                for (int c = 0; c < headerParts.Length; c++)
                {
                    var h = headerParts[c];
                    if (h == "sku") skuIdx = c;
                    else if (h == "barcode" || h == "bar_code") barcodeIdx = c;
                    else if (h == "namabarang" || h == "itemname" || h == "nama" || h == "produk" || h == "nama_barang" || h == "nama barang") nameIdx = c;
                    else if (h == "kategori" || h == "category") categoryIdx = c;
                    else if (h == "brand" || h == "merk") brandIdx = c;
                    else if (h == "hargabeli" || h == "pricebuy" || h == "modal" || h == "harga_beli" || h == "harga beli") priceBuyIdx = c;
                    else if (h == "hargajual" || h == "pricesell" || h == "harga" || h == "harga_jual" || h == "harga jual") priceSellIdx = c;
                    else if (h == "stoktersedia" || h == "stockavailable" || h == "stok" || h == "qty" || h == "stok_tersedia" || h == "stok tersedia") stockQtyIdx = c;
                    else if (h == "minstok" || h == "minstock" || h == "min_stok" || h == "min stok") minStockIdx = c;
                    else if (h == "status") statusIdx = c;
                    else if (h == "photopath" || h == "foto") photoPathIdx = c;
                }
            }

            int startRow = hasHeader ? 1 : 0;

            for (int i = startRow; i < lines.Count; i++)
            {
                var line = lines[i];
                if (string.IsNullOrWhiteSpace(line)) continue;

                var rawParts = line.Split(separator);
                var parts = rawParts.Select(p => p.Trim().Trim('"').Trim('\'')).ToArray();

                if (parts.Length == 0) continue;

                string sku = "";
                string barcode = "";
                string name = "";
                string category = "";
                string brand = "";
                decimal priceBuy = 0;
                decimal priceSell = 0;
                int stockQty = 10;
                int minStock = 5;
                string status = "Aktif";
                string photoPath = "";

                if (hasHeader)
                {
                    if (skuIdx >= 0 && skuIdx < parts.Length) sku = parts[skuIdx];
                    if (barcodeIdx >= 0 && barcodeIdx < parts.Length) barcode = parts[barcodeIdx];
                    if (nameIdx >= 0 && nameIdx < parts.Length) name = parts[nameIdx];
                    if (categoryIdx >= 0 && categoryIdx < parts.Length) category = parts[categoryIdx];
                    if (brandIdx >= 0 && brandIdx < parts.Length) brand = parts[brandIdx];
                    if (priceBuyIdx >= 0 && priceBuyIdx < parts.Length && decimal.TryParse(parts[priceBuyIdx], out var pb)) priceBuy = pb;
                    if (priceSellIdx >= 0 && priceSellIdx < parts.Length && decimal.TryParse(parts[priceSellIdx], out var ps)) priceSell = ps;
                    if (stockQtyIdx >= 0 && stockQtyIdx < parts.Length && int.TryParse(parts[stockQtyIdx], out var sq)) stockQty = sq;
                    if (minStockIdx >= 0 && minStockIdx < parts.Length && int.TryParse(parts[minStockIdx], out var ms)) minStock = ms;
                    if (statusIdx >= 0 && statusIdx < parts.Length && !string.IsNullOrWhiteSpace(parts[statusIdx])) status = parts[statusIdx];
                    if (photoPathIdx >= 0 && photoPathIdx < parts.Length) photoPath = parts[photoPathIdx];
                }
                else
                {
                    sku = parts.Length > 0 ? parts[0] : "";
                    barcode = parts.Length > 1 ? parts[1] : "";
                    name = parts.Length > 2 ? parts[2] : "";
                    category = parts.Length > 3 ? parts[3] : "";
                    brand = parts.Length > 4 ? parts[4] : "";
                    if (parts.Length > 5 && decimal.TryParse(parts[5], out var ps)) priceSell = ps;
                    if (parts.Length > 6 && int.TryParse(parts[6], out var sq)) stockQty = sq;
                    if (parts.Length > 7 && int.TryParse(parts[7], out var ms)) minStock = ms;
                    if (parts.Length > 8 && !string.IsNullOrWhiteSpace(parts[8])) status = parts[8];
                }

                if (string.IsNullOrWhiteSpace(name)) continue;

                if (string.IsNullOrWhiteSpace(category)) category = "Aksesoris HP";
                if (string.IsNullOrWhiteSpace(sku)) sku = $"ACC-{DateTime.Now:yyyyMMdd}-{new Random().Next(1000, 9999)}";
                if (string.IsNullOrWhiteSpace(barcode)) barcode = sku;

                _unitOfWork.ClearChangeTracker();
                var existingItems = await _unitOfWork.Items.FindAsync(i => i.SKU == sku || i.Barcode == barcode || i.ItemName.ToLower() == name.ToLower());
                var item = existingItems.FirstOrDefault();

                if (item == null)
                {
                    item = new Item
                    {
                        SKU = sku,
                        Barcode = barcode,
                        ItemName = name,
                        Category = category,
                        Brand = brand,
                        PriceBuy = priceBuy,
                        PriceSell = priceSell,
                        MinStock = minStock,
                        ItemType = "Barang",
                        PhotoPath = photoPath,
                        Status = string.IsNullOrWhiteSpace(status) ? "Aktif" : status,
                        CreatedDate = DateTime.Now
                    };
                    await _unitOfWork.Items.AddAsync(item);
                    await _unitOfWork.CompleteAsync();

                    var stock = new Stock
                    {
                        ItemID = item.ItemID,
                        Warehouse = "Gudang Utama",
                        QtyOnHand = stockQty,
                        QtyAvailable = stockQty,
                        LastCountDate = DateTime.Now
                    };
                    await _unitOfWork.Stocks.AddAsync(stock);
                    await _unitOfWork.CompleteAsync();
                }
                else
                {
                    _unitOfWork.ClearChangeTracker();
                    item.ItemName = name;
                    if (!string.IsNullOrWhiteSpace(category)) item.Category = category;
                    if (!string.IsNullOrWhiteSpace(brand)) item.Brand = brand;
                    if (priceBuy > 0) item.PriceBuy = priceBuy;
                    if (priceSell > 0) item.PriceSell = priceSell;
                    item.MinStock = minStock;
                    if (!string.IsNullOrWhiteSpace(status)) item.Status = status;
                    if (!string.IsNullOrEmpty(photoPath)) item.PhotoPath = photoPath;

                    _unitOfWork.Items.Update(item);

                    var stocks = await _unitOfWork.Stocks.FindAsync(s => s.ItemID == item.ItemID);
                    var stock = stocks.FirstOrDefault();
                    if (stock != null)
                    {
                        stock.QtyOnHand = stockQty;
                        stock.QtyAvailable = stockQty;
                        _unitOfWork.Stocks.Update(stock);
                    }
                    else
                    {
                        stock = new Stock { ItemID = item.ItemID, Warehouse = "Gudang Utama", QtyOnHand = stockQty, QtyAvailable = stockQty };
                        await _unitOfWork.Stocks.AddAsync(stock);
                    }
                    await _unitOfWork.CompleteAsync();
                }
                _unitOfWork.ClearChangeTracker();
                count++;
            }

            await _unitOfWork.CompleteAsync();

            await ReconcileCorruptedImportedItemsAsync();

            return count;
        }

        public async Task ReconcileCorruptedImportedItemsAsync()
        {
            var allItems = await _unitOfWork.Items.GetAllAsync();
            bool hasChanges = false;
            foreach (var item in allItems)
            {
                var stocks = await _unitOfWork.Stocks.FindAsync(s => s.ItemID == item.ItemID);
                var stock = stocks.FirstOrDefault();

                if (item.PriceSell == 0 && stock != null && stock.QtyOnHand > 1000)
                {
                    item.PriceSell = stock.QtyOnHand;
                    
                    if (item.Category.StartsWith("LCD INFINIX", StringComparison.OrdinalIgnoreCase))
                    {
                        item.ItemName = item.Category;
                        item.Category = "Aksesoris HP";
                    }

                    _unitOfWork.Items.Update(item);

                    stock.QtyOnHand = item.MinStock > 0 ? item.MinStock : 10;
                    stock.QtyAvailable = stock.QtyOnHand;
                    _unitOfWork.Stocks.Update(stock);
                    hasChanges = true;
                }

                // Reconcile Jasa items created via Perakitan
                if (item.Category == "Hasil Rakitan / Jasa" || (item.SKU != null && item.SKU.StartsWith("RKT-", StringComparison.OrdinalIgnoreCase)))
                {
                    string nameLower = item.ItemName?.ToLower() ?? "";
                    if (nameLower.Contains("pasang") || nameLower.Contains("jasa") || nameLower.Contains("rakit") || nameLower.Contains("service") || nameLower.Contains("servis"))
                    {
                        if (item.ItemType != "Jasa")
                        {
                            item.ItemType = "Jasa";
                            item.Category = "Jasa / Service";
                            item.MinStock = 0;
                            _unitOfWork.Items.Update(item);
                            hasChanges = true;
                        }
                    }
                }
            }
            if (hasChanges)
            {
                await _unitOfWork.CompleteAsync();
            }
        }

        private static ItemDto MapToDto(Item item, int stockAvailable)
        {
            return new ItemDto
            {
                ItemID = item.ItemID,
                SKU = item.SKU,
                ItemName = item.ItemName,
                Category = item.Category,
                Brand = item.Brand,
                PriceBuy = item.PriceBuy,
                PriceSell = item.PriceSell,
                MinStock = item.MinStock,
                StockAvailable = stockAvailable,
                Barcode = item.Barcode,
                ItemType = item.ItemType,
                PhotoPath = item.PhotoPath,
                Status = item.Status
            };
        }
    }
}
