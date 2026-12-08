using System.Security.Claims;
using Microsoft.AspNetCore.Authentication;
using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using KasirApp.Business.Services;
using KasirApp.Common.Exceptions;

namespace KasirApp.Web.Controllers
{
    public class AccountController : Controller
    {
        private readonly IAuthService _authService;
        private static readonly System.Collections.Concurrent.ConcurrentDictionary<string, (int Attempts, DateTime? LockoutUntil)> _loginAttempts = new();

        public AccountController(IAuthService authService)
        {
            _authService = authService;
        }

        [HttpGet]
        public async Task<IActionResult> Login(string? returnUrl = null)
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            ViewBag.ReturnUrl = returnUrl;
            return View();
        }

        [HttpPost]
        public async Task<IActionResult> Login(string username, string password, string? returnUrl = null)
        {
            string clientIp = HttpContext.Connection.RemoteIpAddress?.ToString() ?? "local";
            string attemptKey = $"{clientIp}_{username?.Trim().ToLower()}";

            // Cek proteksi brute force / rate limiting
            if (_loginAttempts.TryGetValue(attemptKey, out var attempt) && attempt.LockoutUntil.HasValue)
            {
                if (DateTime.UtcNow < attempt.LockoutUntil.Value)
                {
                    int remainingSeconds = (int)Math.Ceiling((attempt.LockoutUntil.Value - DateTime.UtcNow).TotalSeconds);
                    ViewBag.Error = $"Terlalu banyak percobaan login salah. Akun/IP sementara dikunci demi keamanan. Silakan coba lagi dalam {remainingSeconds} detik.";
                    return View();
                }
                else
                {
                    _loginAttempts.TryRemove(attemptKey, out _);
                }
            }

            if (string.IsNullOrWhiteSpace(username) || string.IsNullOrWhiteSpace(password))
            {
                ViewBag.Error = "Username dan password wajib diisi.";
                return View();
            }

            try
            {
                var user = await _authService.LoginAsync(username.Trim(), password);

                // Reset percobaan gagal jika login berhasil
                _loginAttempts.TryRemove(attemptKey, out _);

                var claims = new List<Claim>
                {
                    new Claim(ClaimTypes.NameIdentifier, user.UserID.ToString()),
                    new Claim(ClaimTypes.Name, user.Username),
                    new Claim(ClaimTypes.GivenName, user.FullName),
                    new Claim(ClaimTypes.Role, user.Role)
                };

                var claimsIdentity = new ClaimsIdentity(claims, CookieAuthenticationDefaults.AuthenticationScheme);

                var authProperties = new AuthenticationProperties
                {
                    IsPersistent = false
                };

                await HttpContext.SignInAsync(
                    CookieAuthenticationDefaults.AuthenticationScheme,
                    new ClaimsPrincipal(claimsIdentity),
                    authProperties);

                if (!string.IsNullOrEmpty(returnUrl) && Url.IsLocalUrl(returnUrl))
                {
                    return Redirect(returnUrl);
                }

                if (user.Role == "Kasir")
                {
                    return RedirectToAction("Index", "Kasir");
                }

                return RedirectToAction("Index", "Dashboard");
            }
            catch (ValidationException ex)
            {
                // Catat kegagalan login untuk rate limiting (maksimal 5 kali salah sebelum lockout 5 menit)
                _loginAttempts.AddOrUpdate(attemptKey,
                    _ => (1, null),
                    (_, cur) =>
                    {
                        int newCount = cur.Attempts + 1;
                        DateTime? lockout = newCount >= 5 ? DateTime.UtcNow.AddMinutes(5) : null;
                        return (newCount, lockout);
                    });

                if (_loginAttempts.TryGetValue(attemptKey, out var curAttempt) && curAttempt.LockoutUntil.HasValue)
                {
                    ViewBag.Error = "Terlalu banyak percobaan login yang salah. Akun/IP dikunci selama 5 menit untuk keamanan.";
                }
                else
                {
                    ViewBag.Error = ex.Message;
                }
                return View();
            }
            catch (Exception ex)
            {
                ViewBag.Error = "Terjadi kesalahan sistem: " + ex.Message;
                return View();
            }
        }

        [HttpGet]
        [HttpPost]
        public async Task<IActionResult> Logout()
        {
            await HttpContext.SignOutAsync(CookieAuthenticationDefaults.AuthenticationScheme);
            return RedirectToAction("Login", "Account");
        }

        [HttpGet]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> Users()
        {
            var users = await _authService.GetAllUsersAsync();
            return View(users);
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> ChangePassword(string oldPassword, string newPassword)
        {
            try
            {
                var uidClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                int userId = int.TryParse(uidClaim, out int uid) ? uid : 1;

                await _authService.ChangePasswordAsync(userId, oldPassword, newPassword);
                TempData["Success"] = "Password Anda berhasil diperbarui!";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }
            return RedirectToAction(nameof(Users));
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> CreateUser(string username, string password, string fullName, string role)
        {
            try
            {
                await _authService.CreateUserAsync(username, password, fullName, role);
                TempData["Success"] = $"Akun pengguna '{username}' ({role}) berhasil dibuat.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }
            return RedirectToAction(nameof(Users));
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> UpdateUser(int userId, string username, string fullName, string role, string? newPassword)
        {
            try
            {
                await _authService.UpdateUserAsync(userId, username, fullName, role, newPassword);
                TempData["Success"] = $"Data pengguna '{username}' berhasil diperbarui.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }
            return RedirectToAction(nameof(Users));
        }

        [HttpPost]
        [Authorize(Roles = "Admin")]
        public async Task<IActionResult> DeleteUser(int userId)
        {
            try
            {
                var uidClaim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value;
                int requestingUserId = int.TryParse(uidClaim, out int uid) ? uid : 0;

                await _authService.DeleteUserAsync(userId, requestingUserId);
                TempData["Success"] = "Akun pengguna berhasil dihapus/dinonaktifkan.";
            }
            catch (Exception ex)
            {
                TempData["Error"] = ex.Message;
            }
            return RedirectToAction(nameof(Users));
        }

        [HttpGet]
        public IActionResult AccessDenied()
        {
            if (User.IsInRole("Kasir"))
            {
                TempData["Error"] = "Akses terbatas: Halaman tersebut khusus untuk Administrator / Owner.";
                return RedirectToAction("Index", "Kasir");
            }
            return RedirectToAction("Login", "Account");
        }
    }
}
