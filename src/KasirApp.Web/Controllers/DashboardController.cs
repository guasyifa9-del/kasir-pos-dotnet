using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using KasirApp.Business.Services;

namespace KasirApp.Web.Controllers
{
    [Authorize]
    public class DashboardController : Controller
    {
        private readonly IReportService _reportService;

        public DashboardController(IReportService reportService)
        {
            _reportService = reportService;
        }

        public async Task<IActionResult> Index()
        {
            if (User.IsInRole("Kasir"))
            {
                return RedirectToAction("Index", "Kasir");
            }

            var summary = await _reportService.GetDashboardSummaryAsync();
            return View(summary);
        }
    }
}
