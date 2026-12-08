using System;
using System.Collections.Generic;
using System.Linq;
using System.Linq.Expressions;
using System.Threading.Tasks;
using Microsoft.EntityFrameworkCore;
using KasirApp.Data.Context;
using KasirApp.Data.Entities;

namespace KasirApp.Data.Repositories
{
    public interface IRepository<T> where T : class
    {
        T? GetById(int id);
        Task<T?> GetByIdAsync(int id);
        IEnumerable<T> GetAll();
        Task<IEnumerable<T>> GetAllAsync();
        IEnumerable<T> Find(Expression<Func<T, bool>> predicate);
        Task<IEnumerable<T>> FindAsync(Expression<Func<T, bool>> predicate);
        void Add(T entity);
        Task AddAsync(T entity);
        void AddRange(IEnumerable<T> entities);
        void Update(T entity);
        void Remove(T entity);
    }

    public class Repository<T> : IRepository<T> where T : class
    {
        protected readonly AppDbContext Context;
        protected readonly DbSet<T> DbSet;

        public Repository(AppDbContext context)
        {
            Context = context;
            DbSet = context.Set<T>();
        }

        public T? GetById(int id) => DbSet.Find(id);

        public async Task<T?> GetByIdAsync(int id) => await DbSet.FindAsync(id);

        public IEnumerable<T> GetAll() => DbSet.AsNoTracking().ToList();

        public async Task<IEnumerable<T>> GetAllAsync() => await DbSet.AsNoTracking().ToListAsync();

        public IEnumerable<T> Find(Expression<Func<T, bool>> predicate) => DbSet.Where(predicate).AsNoTracking().ToList();

        public async Task<IEnumerable<T>> FindAsync(Expression<Func<T, bool>> predicate) => await DbSet.Where(predicate).AsNoTracking().ToListAsync();

        public void Add(T entity) => DbSet.Add(entity);

        public async Task AddAsync(T entity) => await DbSet.AddAsync(entity);

        public void AddRange(IEnumerable<T> entities) => DbSet.AddRange(entities);

        public void Update(T entity)
        {
            var entry = Context.Entry(entity);
            if (entry.State == EntityState.Detached)
            {
                var entityType = Context.Model.FindEntityType(typeof(T));
                var primaryKey = entityType?.FindPrimaryKey();
                if (primaryKey != null)
                {
                    var keyProps = primaryKey.Properties;
                    var keyValues = keyProps.Select(p => p.PropertyInfo != null ? p.PropertyInfo.GetValue(entity) : entry.Property(p.Name).CurrentValue).ToArray();

                    var trackedEntity = Context.ChangeTracker.Entries<T>()
                        .FirstOrDefault(e => {
                            var eValues = keyProps.Select(p => p.PropertyInfo != null ? p.PropertyInfo.GetValue(e.Entity) : e.Property(p.Name).CurrentValue).ToArray();
                            return keyValues.SequenceEqual(eValues);
                        });

                    if (trackedEntity != null)
                    {
                        trackedEntity.State = EntityState.Detached;
                    }
                }
                DbSet.Attach(entity);
            }
            entry.State = EntityState.Modified;
        }

        public void Remove(T entity) => DbSet.Remove(entity);
    }

    public interface IUnitOfWork : IDisposable
    {
        IRepository<User> Users { get; }
        IRepository<Item> Items { get; }
        IRepository<Customer> Customers { get; }
        IRepository<Supplier> Suppliers { get; }
        IRepository<Sale> Sales { get; }
        IRepository<SaleDetail> SaleDetails { get; }
        IRepository<Stock> Stocks { get; }
        IRepository<StockHistory> StockHistories { get; }
        IRepository<HutangPiutang> HutangPiutangs { get; }
        IRepository<Pembayaran> Pembayarans { get; }
        IRepository<AkunPerkiraan> AkunPerkiraans { get; }
        IRepository<Jurnal> Jurnals { get; }
        IRepository<Perakitan> Perakitans { get; }
        IRepository<DetailPerakitan> DetailPerakitans { get; }
        IRepository<CicilanPembayaran> CicilanPembayarans { get; }
        IRepository<AuditLog> AuditLogs { get; }

        void ClearChangeTracker();
        int Complete();
        Task<int> CompleteAsync();
        Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginTransactionAsync();
    }

    public class UnitOfWork : IUnitOfWork
    {
        private readonly AppDbContext _context;

        public UnitOfWork(AppDbContext context)
        {
            _context = context;
            Users = new Repository<User>(_context);
            Items = new Repository<Item>(_context);
            Customers = new Repository<Customer>(_context);
            Suppliers = new Repository<Supplier>(_context);
            Sales = new Repository<Sale>(_context);
            SaleDetails = new Repository<SaleDetail>(_context);
            Stocks = new Repository<Stock>(_context);
            StockHistories = new Repository<StockHistory>(_context);
            HutangPiutangs = new Repository<HutangPiutang>(_context);
            Pembayarans = new Repository<Pembayaran>(_context);
            AkunPerkiraans = new Repository<AkunPerkiraan>(_context);
            Jurnals = new Repository<Jurnal>(_context);
            Perakitans = new Repository<Perakitan>(_context);
            DetailPerakitans = new Repository<DetailPerakitan>(_context);
            CicilanPembayarans = new Repository<CicilanPembayaran>(_context);
            AuditLogs = new Repository<AuditLog>(_context);
        }

        public IRepository<User> Users { get; }
        public IRepository<Item> Items { get; }
        public IRepository<Customer> Customers { get; }
        public IRepository<Supplier> Suppliers { get; }
        public IRepository<Sale> Sales { get; }
        public IRepository<SaleDetail> SaleDetails { get; }
        public IRepository<Stock> Stocks { get; }
        public IRepository<StockHistory> StockHistories { get; }
        public IRepository<HutangPiutang> HutangPiutangs { get; }
        public IRepository<Pembayaran> Pembayarans { get; }
        public IRepository<AkunPerkiraan> AkunPerkiraans { get; }
        public IRepository<Jurnal> Jurnals { get; }
        public IRepository<Perakitan> Perakitans { get; }
        public IRepository<DetailPerakitan> DetailPerakitans { get; }
        public IRepository<CicilanPembayaran> CicilanPembayarans { get; }
        public IRepository<AuditLog> AuditLogs { get; }

        public void ClearChangeTracker() => _context.ChangeTracker.Clear();

        public int Complete() => _context.SaveChanges();

        public async Task<int> CompleteAsync() => await _context.SaveChangesAsync();

        public async Task<Microsoft.EntityFrameworkCore.Storage.IDbContextTransaction> BeginTransactionAsync() => await _context.Database.BeginTransactionAsync();

        public void Dispose() => _context.Dispose();
    }
}
