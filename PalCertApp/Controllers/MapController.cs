using Microsoft.AspNetCore.Mvc;
using System.Text.Json;
using PostalCode.Models;
using System.Net.Http.Json;
using System.Text.Json.Serialization;

namespace PostalCode.Controllers
{
    public class MapController : Controller
    {
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly HttpClient _client;
        private readonly ILogger<MapController> _logger;
        private readonly IConfiguration _config;

        public MapController(IHttpClientFactory httpClientFactory, ILogger<MapController> logger, IConfiguration config)
        {
            _httpClientFactory = httpClientFactory;
            _logger = logger;
            _config = config;
            _client = httpClientFactory.CreateClient("ApiClient");

        }

        /// <summary>
        /// Search for postal codes with enhanced authentication
        /// </summary>
        /// <param name="key">Postal code to search for</param>
        /// <returns>List of postal code results</returns>



        public IActionResult Index()
        {
            ViewBag.MapToken = _config["MapHero:Token"] ?? "QjkJKHHgHxADuaerHdQCuBeRDAQdvqVbIXGH";
            return View();
        }
        [HttpGet]
        public async Task<IActionResult> PendingBuildingsGeoJson()
        {
            var response = await _client.GetFromJsonAsync<ApiResponse<List<Building>>>("building");
            var buildings = response?.Data ?? new List<Building>();

            // فلترة الـ Pending
            var pendingBuildings = buildings
                .Where(b => b.Status?.Equals("Pending", StringComparison.OrdinalIgnoreCase) == true)
                .ToList();

            // تحويل إلى GeoJSON FeatureCollection
            var featureCollection = new
            {
                type = "FeatureCollection",
                features = pendingBuildings.Select(b => new
                {
                    type = "Feature",
                    geometry = b.Feature.Geometry,
                    properties = new
                    {
                        id = b.Id,
                        status = b.Status,
                        type = b.Feature.Properties.Type,
                        postalCode = b.Feature.Properties.Postal  // 👈 أضفنا البوستال هنا
                    }
                })
            };

            return Json(featureCollection);
        }

        [HttpGet("search/postal")]
        public async Task<IActionResult> SearchPostal(string key)
        {
            var response = await _client.GetFromJsonAsync<ApiRes<List<PostalCodeDto>>>($"geo/search?key={key}");

            if (response?.Data == null || !response.Data.Any())
                return NotFound("No postal codes found");

            return Ok(response);
        }

        [HttpGet("search/place")]
        public async Task<IActionResult> SearchPlace(string key)
        {
            //var response = await _client.GetFromJsonAsync<ApiRes<List<PlaceDto>>>($"geo/place-search?key={key}");
            var response = await _client.GetFromJsonAsync<ApiResponse<List<PlaceDto>>>($"geo/place-search?key={key}");
            var data = response?.Data ?? new List<PlaceDto>();
            if (response?.Data == null || !response.Data.Any())
                return NotFound("No places found");

            return Ok(data);
        }

    }
}
