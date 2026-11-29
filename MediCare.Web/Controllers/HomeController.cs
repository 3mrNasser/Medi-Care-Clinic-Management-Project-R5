using System.Diagnostics;
using Microsoft.AspNetCore.Mvc;
using MediCare.Services.Interfaces;
using MediCare.Web.Models;

namespace MediCare.Web.Controllers;

public class HomeController : Controller
{
    private readonly IDoctorService _doctorService;
    private readonly ISpecializationService _specializations;

    public HomeController(IDoctorService doctorService, ISpecializationService specializations)
    {
        _doctorService = doctorService;
        _specializations = specializations;
    }

    // Landing page. The hero card shows real numbers and a real doctor from the database (no made-up stats).
    public async Task<IActionResult> Index()
    {
        var doctors = (await _doctorService.SearchAsync(null, null, null)).ToList();
        ViewBag.DoctorCount = doctors.Count;
        ViewBag.SpecialtyCount = (await _specializations.GetActiveNamesAsync()).Count();
        ViewBag.FeaturedDoctor = doctors.FirstOrDefault();
        return View();
    }

    public IActionResult Privacy()
    {
        return View();
    }

    [ResponseCache(Duration = 0, Location = ResponseCacheLocation.None, NoStore = true)]
    public IActionResult Error()
    {
        return View(new ErrorViewModel { RequestId = Activity.Current?.Id ?? HttpContext.TraceIdentifier });
    }
}
