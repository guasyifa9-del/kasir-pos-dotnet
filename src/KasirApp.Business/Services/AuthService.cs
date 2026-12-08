using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using KasirApp.Business.DTOs;
using KasirApp.Common.Exceptions;
using KasirApp.Common.Utilities;
using KasirApp.Data.Entities;
using KasirApp.Data.Repositories;

namespace KasirApp.Business.Services
{
    public interface IAuthService
    {
        Task<UserDto> LoginAsync(string username, string password);
        Task<IEnumerable<UserDto>> GetAllUsersAsync();
        Task<UserDto> CreateUserAsync(string username, string password, string fullName, string role);
        Task<bool> ChangePasswordAsync(int userId, string oldPassword, string newPassword);
        Task<bool> UpdateUserAsync(int userId, string username, string fullName, string role, string? newPassword = null);
        Task<bool> DeleteUserAsync(int userId, int requestingUserId);
    }

    public class AuthService : IAuthService
    {
        private readonly IUnitOfWork _unitOfWork;

        public AuthService(IUnitOfWork unitOfWork)
        {
            _unitOfWork = unitOfWork;
        }

        public async Task<UserDto> LoginAsync(string username, string password)
        {
            var users = await _unitOfWork.Users.FindAsync(u => u.Username.ToLower() == username.ToLower());
            var user = users.FirstOrDefault();

            if (user == null || !CryptoUtil.VerifyPassword(password, user.PasswordHash))
            {
                throw new ValidationException("Username atau password salah.");
            }

            if (!user.IsActive)
            {
                throw new ValidationException("Akun pengguna tidak aktif.");
            }

            // Migrasi otomatis password lama (SHA-256) ke PBKDF2 dengan salt saat user berhasil login
            if (CryptoUtil.NeedsRehash(user.PasswordHash))
            {
                user.PasswordHash = CryptoUtil.HashPassword(password);
            }

            user.LastLoginDate = DateTime.Now;
            _unitOfWork.Users.Update(user);
            await _unitOfWork.CompleteAsync();

            return MapToDto(user);
        }

        public async Task<IEnumerable<UserDto>> GetAllUsersAsync()
        {
            var users = await _unitOfWork.Users.GetAllAsync();
            return users.Select(MapToDto).ToList();
        }

        public async Task<UserDto> CreateUserAsync(string username, string password, string fullName, string role)
        {
            var existing = await _unitOfWork.Users.FindAsync(u => u.Username.ToLower() == username.ToLower());
            if (existing.Any())
            {
                throw new ValidationException("Username sudah digunakan.");
            }

            var user = new User
            {
                Username = username,
                PasswordHash = CryptoUtil.HashPassword(password),
                FullName = fullName,
                Role = role,
                Branch = "Pusat",
                IsActive = true,
                CreatedDate = DateTime.Now
            };

            await _unitOfWork.Users.AddAsync(user);
            await _unitOfWork.CompleteAsync();

            return MapToDto(user);
        }

        public async Task<bool> ChangePasswordAsync(int userId, string oldPassword, string newPassword)
        {
            var user = await _unitOfWork.Users.GetByIdAsync(userId);
            if (user == null) throw new NotFoundException("Pengguna tidak ditemukan.");

            if (!CryptoUtil.VerifyPassword(oldPassword, user.PasswordHash))
            {
                throw new ValidationException("Password lama Anda salah.");
            }

            user.PasswordHash = CryptoUtil.HashPassword(newPassword);
            _unitOfWork.Users.Update(user);
            await _unitOfWork.CompleteAsync();
            return true;
        }

        public async Task<bool> UpdateUserAsync(int userId, string username, string fullName, string role, string? newPassword = null)
        {
            var user = await _unitOfWork.Users.GetByIdAsync(userId);
            if (user == null) throw new NotFoundException("Pengguna tidak ditemukan.");

            user.Username = username;
            user.FullName = fullName;
            user.Role = role;

            if (!string.IsNullOrEmpty(newPassword))
            {
                user.PasswordHash = CryptoUtil.HashPassword(newPassword);
            }

            _unitOfWork.Users.Update(user);
            await _unitOfWork.CompleteAsync();
            return true;
        }

        public async Task<bool> DeleteUserAsync(int userId, int requestingUserId)
        {
            var user = await _unitOfWork.Users.GetByIdAsync(userId);
            if (user == null) throw new NotFoundException("Pengguna tidak ditemukan.");

            if (userId == requestingUserId)
            {
                throw new ValidationException("Anda tidak bisa menghapus akun Anda sendiri yang sedang login.");
            }

            if (user.Role == "Admin")
            {
                var allUsers = await _unitOfWork.Users.GetAllAsync();
                var activeAdminCount = allUsers.Count(u => u.Role == "Admin" && u.IsActive);
                if (activeAdminCount <= 1)
                {
                    throw new ValidationException("Tidak bisa menghapus Admin terakhir. Minimal harus ada 1 akun Admin aktif.");
                }
            }

            // Cek apakah user ini pernah tercatat sebagai kasir di transaksi penjualan/perakitan
            var hasSales = (await _unitOfWork.Sales.FindAsync(s => s.UserID == userId)).Any();
            var hasAssemblies = (await _unitOfWork.Perakitans.FindAsync(p => p.UserID == userId)).Any();

            if (hasSales || hasAssemblies)
            {
                // Riwayat transaksi lama merujuk ke akun ini — jangan hapus total, cukup nonaktifkan
                user.IsActive = false;
                _unitOfWork.Users.Update(user);
            }
            else
            {
                _unitOfWork.Users.Remove(user);
            }

            await _unitOfWork.CompleteAsync();
            return true;
        }

        private static UserDto MapToDto(User user)
        {
            return new UserDto
            {
                UserID = user.UserID,
                Username = user.Username,
                FullName = user.FullName,
                Role = user.Role,
                Branch = user.Branch,
                IsActive = user.IsActive
            };
        }
    }
}
