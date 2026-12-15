using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PostalCode.Models;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PostalCode.Controllers
{
    [Authorize(Roles ="Admin")]
    public class BuildingController : Controller
    {
        private readonly HttpClient _client;

        public BuildingController(IHttpClientFactory factory)
        {
            _client = factory.CreateClient("PostalAPI");
            if (_client.BaseAddress is null)
                throw new InvalidOperationException("ApiClient BaseAddress is not set. Check Program.cs ApiClient registration.");
        }

        public async Task<IActionResult> Pending()
        {
            var response = await _client.GetFromJsonAsync<ApiResponse<List<Building>>>("building");
            var buildings = response?.Data ?? new List<Building>();
            var pendingBuildings = buildings
                .Where(b => b.Status?.Equals("Pending", StringComparison.OrdinalIgnoreCase) == true)
                .ToList();

            return View(pendingBuildings);
        }

        [HttpGet]
        public async Task<IActionResult> PendingBuildingsGeoJson()
        {
            var response = await _client.GetFromJsonAsync<ApiResponse<List<Building>>>("building");
            var buildings = response?.Data ?? new List<Building>();

            var pendingBuildings = buildings
                .Where(b => b.Status?.Equals("Pending", StringComparison.OrdinalIgnoreCase) == true)
                .ToList();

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
                        postalCode = b.Feature.Properties.Postal
                    }
                })
            };

            return Json(featureCollection);
        }

        public IActionResult Map()
        {
            ViewBag.MapToken = "mh_pk_A0N6Duxlgona_9iyhzp5qWOfrCJ5Ykb9E3baXJwY7kc";
            return View();
        }

        public IActionResult Create() => View();

        [HttpPost]
        public async Task<IActionResult> Create(Building building)
        {
            try
            {
                if (!string.IsNullOrWhiteSpace(building.Feature?.Geometry?.CoordinatesRaw))
                {
                    building.Feature.Geometry.Coordinates =
                        JsonSerializer.Deserialize<List<List<List<List<double>>>>>(building.Feature.Geometry.CoordinatesRaw)!;
                }
                else
                {
                    ModelState.AddModelError("Feature.Geometry.CoordinatesRaw", "Coordinates are required.");
                    return View(building);
                }

                building.Feature.Geometry.Type = "MultiPolygon";

                if (string.IsNullOrWhiteSpace(building.Feature?.Properties?.Type))
                {
                    ModelState.AddModelError("Feature.Properties.Type", "Building type is required.");
                    return View(building);
                }

                if (string.IsNullOrWhiteSpace(building.Status))
                    building.Status = "pending";

                var feature = new
                {
                    type = "Feature",
                    geometry = new
                    {
                        type = "MultiPolygon",
                        coordinates = building.Feature.Geometry.Coordinates
                    },
                    properties = new
                    {
                        type = building.Feature.Properties.Type
                    }
                };

                var response = await _client.PostAsJsonAsync("building", feature);

                if (response.IsSuccessStatusCode)
                {
                    TempData["Success"] = "Building created successfully.";
                    return RedirectToAction(nameof(Pending));
                }

                ModelState.AddModelError("", $"Error creating building: {await response.Content.ReadAsStringAsync()}");
            }
            catch (JsonException ex)
            {
                ModelState.AddModelError("Feature.Geometry.CoordinatesRaw", $"Invalid coordinates format: {ex.Message}");
            }
            catch (Exception ex)
            {
                ModelState.AddModelError("", $"Unexpected error: {ex.Message}");
            }

            return View(building);
        }

        public async Task<IActionResult> Delete(string id)
        {
            var response = await _client.DeleteAsync($"building?id={id}");

            if (response.IsSuccessStatusCode)
            {
                TempData["Success"] = "Building deleted successfully.";
                return RedirectToAction(nameof(Pending));
            }

            return BadRequest("Failed to delete building.");
        }

        [HttpGet]
        public async Task<IActionResult> Edit(string id)
        {
            var response = await _client.GetFromJsonAsync<ApiResponse<List<Building>>>("building");
            var buildings = response?.Data ?? new List<Building>();

            var building = buildings.FirstOrDefault(u => u.Id == id);
            if (building == null)
                return NotFound();

            building.CoordinatesJson = JsonSerializer.Serialize(building.Feature.Geometry.Coordinates);
            return View(building);
        }

        [HttpPost]
        public async Task<IActionResult> Edit(Building building)
        {
            try
            {
                var existingResponse = await _client.GetAsync($"building?id={building.Id}");
                if (!existingResponse.IsSuccessStatusCode)
                {
                    ModelState.AddModelError("", "Failed to load building data.");
                    return View(building);
                }

                var json = await existingResponse.Content.ReadAsStringAsync();
                var result = JsonSerializer.Deserialize<ApiResponse<List<Building>>>(json,
                    new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

                var existingBuilding = result?.Data?.FirstOrDefault(u => u.Id == building.Id);
                if (existingBuilding == null)
                {
                    ModelState.AddModelError("", "Building not found.");
                    return View(building);
                }

                existingBuilding.Feature.Geometry.Coordinates =
                    JsonSerializer.Deserialize<List<List<List<List<double>>>>>(building.CoordinatesJson)!;

                existingBuilding.Feature.Geometry.Type = "MultiPolygon";

                if (!string.IsNullOrEmpty(building.Feature?.Properties?.Type))
                    existingBuilding.Feature.Properties.Type = building.Feature.Properties.Type;

                if (!string.IsNullOrEmpty(building.Status))
                    existingBuilding.Status = building.Status;

                var response = await _client.PutAsJsonAsync("building", existingBuilding);

                if (response.IsSuccessStatusCode)
                {
                    TempData["Success"] = "Building updated successfully.";
                    return RedirectToAction(nameof(Pending));
                }

                ModelState.AddModelError("", "Failed to update building.");
            }
            catch (JsonException)
            {
                ModelState.AddModelError("CoordinatesJson", "Invalid coordinates JSON format.");
            }

            return View(building);
        }

        [HttpGet]
        public async Task<IActionResult> Details(string id)
        {
            var response = await _client.GetAsync("building");
            if (!response.IsSuccessStatusCode)
                return NotFound();

            var json = await response.Content.ReadAsStringAsync();

            var result = JsonSerializer.Deserialize<ApiResponse<List<Building>>>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                UnknownTypeHandling = JsonUnknownTypeHandling.JsonElement
            });

            var building = result?.Data?.FirstOrDefault(u => u.Id == id);
            if (building == null)
                return NotFound();

            return View(building);
        }
    }
}
