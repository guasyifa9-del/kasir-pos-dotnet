using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using KasirApp.Web.Models;

namespace KasirApp.Web.Controllers;

public class HomeController : Controller
{
    public IActionResult Index()
    {
        return View();
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        var exceptionHandlerPathFeature = HttpContext.Features.Get<Microsoft.AspNetCore.Diagnostics.IExceptionHandlerPathFeature>();
        
        var errorViewModel = new ErrorViewModel
        {
            RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier
        };

        if (exceptionHandlerPathFeature != null)
        {
            ViewBag.ErrorMessage = exceptionHandlerPathFeature.Error?.Message;
            ViewBag.ErrorPath = exceptionHandlerPathFeature.Path;
            ViewBag.StackTrace = exceptionHandlerPathFeature.Error?.StackTrace;
            ViewBag.ExceptionType = exceptionHandlerPathFeature.Error?.GetType().Name;
        }

        return View(errorViewModel);
    }
}
