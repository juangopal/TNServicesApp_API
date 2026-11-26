using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using TNServicesApp_API.Authorization;
using TNServicesApp_API.Models;
using TNServicesApp_API.Repositories.IRepositories;

namespace TNServicesApp_API.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    [Authorize]   // Require login for the whole controller
    [PermissionAccess("admin", "superAdmin")] // Applies to ALL actions unless overridden
    public class DashboardController : Controller
    {
        private readonly IDashboardRepository _dashboardRepository;

        public DashboardController(IDashboardRepository dashboardRepository)
        {
            _dashboardRepository = dashboardRepository;
        }

        [HttpGet("sslc-summary")]
        [PermissionAccess("staff", "admin", "superAdmin")] // Overrides controller-level restriction
        public async Task<IActionResult> GetDashboardData()
        {
            // No try/catch needed. Global exception handler in Program.cs handles 500s.
            var response = await _dashboardRepository.GetSslcDataAsync();
            return Ok(response);
        }

        [HttpGet("hsc-summary")]
        public async Task<IActionResult> GetHscData()
        {
            var response = await _dashboardRepository.GetHscDataAsync();
            return Ok(response);
        }

        [HttpPost("sslc-insert")]
        public async Task<IActionResult> InsertSslcData([FromBody] StudentsInsertRequest sslcData)
        {
            var response = await _dashboardRepository.SSLCInsertDataAsync(sslcData);

            // Check the standardized status and return appropriate HTTP code
            if (response.OutStatus != "pass")
                return BadRequest(response);

            return Ok(response);
        }

        [HttpPost("hsc-insert")]
        public async Task<IActionResult> InsertHSCData([FromBody] HSC_InsertRequest hscData)
        {
            var response = await _dashboardRepository.HSCInsertDataAsync(hscData);

            if (response.OutStatus != "pass")
                return BadRequest(response);

            return Ok(response);
        }
    }
}