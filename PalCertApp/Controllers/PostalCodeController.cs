using DotSpatial.Projections;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using Microsoft.Data.SqlClient;
using NetTopologySuite.IO;
using PostalCode.Models;
using System.Data;
using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using NetTopologySuite.Geometries;
using NtsGeometry = NetTopologySuite.Geometries.Geometry;
using NtsPoint = NetTopologySuite.Geometries.Point;
using NtsWkbReader = NetTopologySuite.IO.WKBReader;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using System;
using PostalCode.Data;
using System.Security.Claims;
using System.Globalization;

namespace PalCodeMap.Controllers
{
    [ApiController]
    [Route("api/[controller]")]
    public class PostalCodeController : ControllerBase
    {
        private readonly IHttpClientFactory _httpClientFactory;
        private readonly ILogger<PostalCodeController> _logger;
        private readonly HttpClient _client;
        private readonly IConfiguration _config;
        private readonly ZinnarDbContext _db;


        public PostalCodeController(IHttpClientFactory httpClientFactory, ILogger<PostalCodeController> logger, IConfiguration config, ZinnarDbContext db)
        {
            _httpClientFactory = httpClientFactory;
            _logger = logger;
            _client = httpClientFactory.CreateClient("PostalAPI");
            _config = config;
            _db = db;
        }

        // Helper: يبني URI مطلق اعتمادًا على BaseAddress
        private static Uri BuildUri(HttpClient client, string relative)
        {
            if (client.BaseAddress is null)
                throw new InvalidOperationException("PostalAPI BaseAddress is not set.");

            // relative مثل: "geo/search?key=...."
            return new Uri(client.BaseAddress, relative);
        }

        [HttpPost("route/multi-stop")]
        public async Task<IActionResult> MultiStopRoute([FromBody] MapHeroRouteRequest request)
        {
            if (request == null)
                return BadRequest(new { status = 400, message = "Route request is required." });

            if (!IsValidRoutePoint(request.Start) || !IsValidRoutePoint(request.End))
                return BadRequest(new { status = 400, message = "Start and end coordinates are required." });

            if (request.Stops != null && request.Stops.Any(stop => !IsValidRoutePoint(stop)))
                return BadRequest(new { status = 400, message = "All stop coordinates must be valid." });

            var mapHeroToken = _config["MapHero:Token"];
            if (string.IsNullOrWhiteSpace(mapHeroToken))
                return StatusCode(500, new { status = 500, message = "MapHero route token is not configured." });

            try
            {
                var routeType = string.IsNullOrWhiteSpace(request.RouteType)
                    ? "Fastest"
                    : request.RouteType.Trim();

                var payload = new
                {
                    routeType,
                    start = new { lat = request.Start!.Lat, lng = request.Start.Lng },
                    end = new { lat = request.End!.Lat, lng = request.End.Lng },
                    stops = (request.Stops ?? new List<MapHeroRoutePoint>())
                        .Select(stop => new { lat = stop.Lat, lng = stop.Lng })
                        .ToList()
                };

                var jsonOptions = new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
                };

                var json = JsonSerializer.Serialize(payload, jsonOptions);
                var content = new StringContent(json, Encoding.UTF8, "application/json");
                var client = _httpClientFactory.CreateClient("MapHeroAPI");

                _logger.LogInformation("Calling MapHero multi-stop route API with {stops} stop(s).", payload.stops.Count);

                var response = await client.PostAsync("route/multi-stop", content);
                var body = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    return StatusCode((int)response.StatusCode, new
                    {
                        status = (int)response.StatusCode,
                        message = string.IsNullOrWhiteSpace(body) ? "MapHero route API request failed." : body
                    });
                }

                if (string.IsNullOrWhiteSpace(body))
                    return Ok(new { status = 200, message = "Route calculated successfully." });

                return Content(body, "application/json", Encoding.UTF8);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error calculating MapHero multi-stop route.");
                return StatusCode(500, new { status = 500, message = ex.Message });
            }
        }

        private static bool IsValidRoutePoint(MapHeroRoutePoint? point)
        {
            if (point == null) return false;

            return !double.IsNaN(point.Lat)
                && !double.IsInfinity(point.Lat)
                && !double.IsNaN(point.Lng)
                && !double.IsInfinity(point.Lng)
                && point.Lat is >= -90 and <= 90
                && point.Lng is >= -180 and <= 180;
        }

        public sealed class MapHeroRouteRequest
        {
            public string? RouteType { get; set; }
            public MapHeroRoutePoint? Start { get; set; }
            public MapHeroRoutePoint? End { get; set; }
            public List<MapHeroRoutePoint>? Stops { get; set; }
        }

        public sealed class MapHeroRoutePoint
        {
            public double Lat { get; set; }
            public double Lng { get; set; }
        }

        [HttpGet("town-zone")]
        public async Task<IActionResult> GetTownZone([FromQuery] string town)
        {
            if (string.IsNullOrWhiteSpace(town))
                return BadRequest();

            var normalized =
                ArabicNormalizer.Normalize(town);

            var result =
                await _db.PostalCodes

                .Where(p =>
                    ArabicNormalizer
                    .Normalize(p.TownName)
                    .Contains(normalized)
                )

                .Select(p => new {

                    postal =
                        p.PostCode,

                    town =
                        p.TownName,

                    district =
                        p.District

                })

                .FirstOrDefaultAsync();

            return Ok(new
            {

                data = result

            });
        }

        [HttpGet("smart-autocomplete")]
        public async Task<IActionResult> SmartAutocomplete([FromQuery] string q, int take = 15)
        {
            if (string.IsNullOrWhiteSpace(q))
                return Ok(new { data = Array.Empty<object>() });

            q = q.Trim();

            var tokens = q.Split(' ', StringSplitOptions.RemoveEmptyEntries);

            var textTokens = tokens
                .Where(t => !t.All(char.IsDigit))
                .ToList();

            var numberToken = tokens
                .FirstOrDefault(t => t.All(char.IsDigit));

            IQueryable<Postal> query = _db.Postals.AsNoTracking();

            // 🔹 فلترة نصية
            foreach (var txt in textTokens)
            {
                query = query.Where(p =>
                    EF.Functions.Like(p.District, $"%{txt}%") ||
                    EF.Functions.Like(p.Town, $"%{txt}%"));
            }

            // 🔹 فلترة رقمية
            if (!string.IsNullOrEmpty(numberToken))
            {
                query = query.Where(p =>
                    EF.Functions.Like(p.Postal1.ToString(), numberToken + "%"));
            }

            // 🔥 limit أولي لتحسين الأداء
            var baseQuery = query.Take(200);

            // ========================
            // محافظة → towns
            // ========================
            if (textTokens.Count == 1 && numberToken == null)
            {
                var towns = await baseQuery
                    .GroupBy(p => new { p.District, p.Town })
                    .Select(g => new
                    {
                        type = "town",
                        name = g.Key.Town,
                        district = g.Key.District
                    })
                    .Take(take)
                    .ToListAsync();

                if (towns.Any())
                    return Ok(new { data = towns });
            }

            // ========================
            // postal
            // ========================
            var results = await baseQuery
                .OrderBy(p => p.Postal1)
                .Select(p => new
                {
                    type = "postal",
                    postal = p.Postal1,
                    district = p.District,
                    town = p.Town,
                    latitude = p.Latitude,
                    longitude = p.Longitude
                })
                .Take(take)
                .ToListAsync();

            if (results.Any())
                return Ok(new { data = results });

            // ========================
            // 🔥 fallback → place API
            // ========================
            try
            {
                var requestUri = BuildUri(_client,
                    $"geo/place-autocomplete?key={Uri.EscapeDataString(q)}");

                var response = await _client.GetAsync(requestUri);

                if (!response.IsSuccessStatusCode)
                    return Ok(new { data = Array.Empty<object>() });

                var body = await response.Content.ReadAsStringAsync();

                var json = JsonSerializer.Deserialize<JsonElement>(body);

                return Ok(json);
            }
            catch
            {
                return Ok(new { data = Array.Empty<object>() });
            }
        }
        [HttpGet("postal-autocomplete")]
        public async Task<IActionResult> PostalAutocomplete([FromQuery] string key, [FromQuery] int take = 10)
        {
            if (string.IsNullOrWhiteSpace(key))
                return Ok(new { data = Array.Empty<object>() });

            // أرقام فقط
            key = new string(key.Where(char.IsDigit).ToArray());
            if (key.Length < 2)
                return Ok(new { data = Array.Empty<object>() });

            take = Math.Clamp(take, 1, 30);

            var results = await _db.Postals
                .AsNoTracking()
                .Where(p =>
                    p.Postal1 != null &&
                    EF.Functions.Like(p.Postal1.ToString(), key + "%")
                )
                .OrderBy(p => p.Postal1)
                .Select(p => new
                {
                    postal = p.Postal1,
                    district = p.District,
                    town = p.Town,
                    latitude = p.Latitude,
                    longitude = p.Longitude
                })
                .Take(take)
                .ToListAsync();

            return Ok(new { data = results });
        }
        [HttpGet("place-autocomplete")]
        public async Task<IActionResult> PlaceAutocomplete([FromQuery] string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return Ok(new { data = Array.Empty<object>() });
            }

            key = key.Trim();

            try
            {
                // 🔹 البحث أولاً في قاعدة البيانات
                var localResults = await _db.Postals
                    .AsNoTracking()
                    .Where(p =>
                        (p.District != null && EF.Functions.Like(p.District, $"%{key}%")) ||
                        (p.Town != null && EF.Functions.Like(p.Town, $"%{key}%"))
                    )
                    .Select(p => new
                    {
                        nameAr = p.Town,
                        governorateAr = p.District,
                        localityAr = p.Town,
                        latitude = p.Latitude,
                        longitude = p.Longitude,
                        type = "building"
                    })
                    .Distinct()
                    .Take(10)
                    .ToListAsync();

                // ✅ إذا وجد نتائج محلية نرجعها مباشرة
                if (localResults.Any())
                {
                    return Ok(new { data = localResults });
                }

                // 🔹 إذا لم يجد نتائج → استدعاء API الخارجي
                _logger.LogInformation("🌍 No local results, calling external API for key: {key}", key);

                var requestUri = BuildUri(_client,
                    $"geo/place-autocomplete?key={Uri.EscapeDataString(key)}");

                var response = await _client.GetAsync(requestUri);
                var body = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    return StatusCode((int)response.StatusCode, new
                    {
                        status = (int)response.StatusCode,
                        message = body
                    });
                }

                var json = JsonSerializer.Deserialize<object>(body);

                return Ok(json);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Error in place autocomplete for key: {key}", key);

                return StatusCode(500, new
                {
                    status = 500,
                    message = ex.Message
                });
            }
        }

        [HttpGet("reverse-geocode/postal")]
        public async Task<IActionResult> ReverseGeocodePostal([FromQuery] double latitude, [FromQuery] double longitude)
        {
            try
            {
                var url = $"https://api.palcode.ps/geo/reverse-geocode?latitude={latitude}&longitude={longitude}";
                _logger.LogInformation("📬 Calling Reverse Postal Geocode API: {url}", url);

                var response = await _client.GetAsync(url);
                var body = await response.Content.ReadAsStringAsync();

                _logger.LogInformation("🟢 Postal Reverse Response ({status}): {body}", response.StatusCode, body);

                if (!response.IsSuccessStatusCode)
                {
                    return StatusCode((int)response.StatusCode, new
                    {
                        status = (int)response.StatusCode,
                        message = body
                    });
                }

                var json = JsonSerializer.Deserialize<object>(body);
                return Ok(json);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Error in Postal Reverse Geocode");
                return StatusCode(500, new { status = 500, message = ex.Message });
            }
        }

        [HttpGet("reverse-geocode/place")]
        public async Task<IActionResult> ReverseGeocodePlace([FromQuery] double latitude, [FromQuery] double longitude)
        {
            try
            {
                var url = $"https://api.palcode.ps/geo/place-reverse-geocode?latitude={latitude}&longitude={longitude}";
                _logger.LogInformation("📍 Calling Reverse Place Geocode API: {url}", url);

                var response = await _client.GetAsync(url);
                var body = await response.Content.ReadAsStringAsync();

                _logger.LogInformation("🟢 Place Reverse Response ({status}): {body}", response.StatusCode, body);

                if (!response.IsSuccessStatusCode)
                {
                    return StatusCode((int)response.StatusCode, new
                    {
                        status = (int)response.StatusCode,
                        message = body
                    });
                }

                var json = JsonSerializer.Deserialize<object>(body);
                return Ok(json);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Error in Place Reverse Geocode");
                return StatusCode(500, new { status = 500, message = ex.Message });
            }
        }
        //[HttpPost("route/multi-stop")]
        //public async Task<IActionResult> MultiStopRoute([FromBody] MapHeroRouteRequest request)
        //{
        //    if (request == null)
        //        return BadRequest(new { status = 400, message = "Route request is required." });

        //    if (!IsValidRoutePoint(request.Start) || !IsValidRoutePoint(request.End))
        //        return BadRequest(new { status = 400, message = "Start and end coordinates are required." });

        //    if (request.Stops != null && request.Stops.Any(stop => !IsValidRoutePoint(stop)))
        //        return BadRequest(new { status = 400, message = "All stop coordinates must be valid." });

        //    var mapHeroToken = _config["MapHero:Token"];
        //    if (string.IsNullOrWhiteSpace(mapHeroToken))
        //        return StatusCode(500, new { status = 500, message = "MapHero route token is not configured." });

        //    try
        //    {
        //        var routeType = string.IsNullOrWhiteSpace(request.RouteType)
        //            ? "Fastest"
        //            : request.RouteType.Trim();

        //        var payload = new
        //        {
        //            routeType,
        //            start = new { lat = request.Start!.Lat, lng = request.Start.Lng },
        //            end = new { lat = request.End!.Lat, lng = request.End.Lng },
        //            stops = (request.Stops ?? new List<MapHeroRoutePoint>())
        //                .Select(stop => new { lat = stop.Lat, lng = stop.Lng })
        //                .ToList()
        //        };

        //        var jsonOptions = new JsonSerializerOptions
        //        {
        //            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
        //            DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
        //        };

        //        var json = JsonSerializer.Serialize(payload, jsonOptions);
        //        var content = new StringContent(json, Encoding.UTF8, "application/json");
        //        var client = _httpClientFactory.CreateClient("MapHeroAPI");

        //        _logger.LogInformation("Calling MapHero multi-stop route API with {stops} stop(s).", payload.stops.Count);

        //        var response = await client.PostAsync("route/multi-stop", content);
        //        var body = await response.Content.ReadAsStringAsync();

        //        if (!response.IsSuccessStatusCode)
        //        {
        //            return StatusCode((int)response.StatusCode, new
        //            {
        //                status = (int)response.StatusCode,
        //                message = string.IsNullOrWhiteSpace(body) ? "MapHero route API request failed." : body
        //            });
        //        }

        //        if (string.IsNullOrWhiteSpace(body))
        //            return Ok(new { status = 200, message = "Route calculated successfully." });

        //        return Content(body, "application/json", Encoding.UTF8);
        //    }
        //    catch (Exception ex)
        //    {
        //        _logger.LogError(ex, "Error calculating MapHero multi-stop route.");
        //        return StatusCode(500, new { status = 500, message = ex.Message });
        //    }
        //}

        //private static bool IsValidRoutePoint(MapHeroRoutePoint? point)
        //{
        //    if (point == null) return false;

        //    return !double.IsNaN(point.Lat)
        //        && !double.IsInfinity(point.Lat)
        //        && !double.IsNaN(point.Lng)
        //        && !double.IsInfinity(point.Lng)
        //        && point.Lat is >= -90 and <= 90
        //        && point.Lng is >= -180 and <= 180;
        //}

        //public sealed class MapHeroRouteRequest
        //{
        //    public string? RouteType { get; set; }
        //    public MapHeroRoutePoint? Start { get; set; }
        //    public MapHeroRoutePoint? End { get; set; }
        //    public List<MapHeroRoutePoint>? Stops { get; set; }
        //}

        //public sealed class MapHeroRoutePoint
        //{
        //    public double Lat { get; set; }
        //    public double Lng { get; set; }
        //}
        [Authorize]
        [HttpGet("building-by-postal")]
        public async Task<IActionResult> GetBuildingByPostal(
    [FromQuery] string postal)
        {
            if (string.IsNullOrWhiteSpace(postal))
            {
                return BadRequest(new
                {
                    status = 400,
                    message = "Postal code is required."
                });
            }

            try
            {
                postal = postal.Trim();

                // جلب جميع المباني من الـ API الخارجي
                var response =
                    await _client.GetFromJsonAsync<
                        ApiResponse<List<Building>>
                    >("building");

                var buildings =
                    response?.Data ??
                    new List<Building>();

                // البحث عن المبنى الذي يحمل نفس الـ postal
                var building =
                    buildings.FirstOrDefault(b =>
                        string.Equals(
                            b.Feature?.Properties?.Postal?.Trim(),
                            postal,
                            StringComparison.OrdinalIgnoreCase
                        )
                    );

                if (building == null)
                {
                    return NotFound(new
                    {
                        status = 404,
                        message =
                            $"No building found with postal code {postal}"
                    });
                }

                return Ok(new
                {
                    status = 200,
                    message = "Building found successfully.",
                    data = building
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Error finding building by postal {postal}",
                    postal
                );

                return StatusCode(500, new
                {
                    status = 500,
                    message = ex.Message
                });
            }
        }

        private (double Latitude, double Longitude)? GetBuildingCenter(
    GeometryData? geometry)
        {
            if (geometry == null ||
                geometry.Coordinates == null ||
                geometry.Coordinates.Count == 0)
            {
                return null;
            }

            try
            {
                // MultiPolygon:
                // Coordinates[0] = Polygon
                // Coordinates[0][0] = Outer Ring
                // Coordinates[0][0][i] = [Longitude, Latitude]

                var ring = geometry.Coordinates[0][0];

                if (ring == null || ring.Count == 0)
                    return null;

                double longitude = 0;
                double latitude = 0;
                int count = 0;

                foreach (var point in ring)
                {
                    if (point == null || point.Count < 2)
                        continue;

                    longitude += point[0];
                    latitude += point[1];

                    count++;
                }

                if (count == 0)
                    return null;

                longitude /= count;
                latitude /= count;

                return (latitude, longitude);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to calculate building center.");
                return null;
            }
        }




        [Authorize(Roles = "Admin,Drawing")]
        [HttpPost("create-building")]
        public async Task<IActionResult> CreateBuilding(
           [FromBody] BuildingCreateRequest request)
        {
            if (request == null || request.Geometry == null)
            {
                return BadRequest(new
                {
                    status = 400,
                    message = "Invalid building data."
                });
            }

            // هوية المستخدم الذي سجّل الدخول إلى موقعك
            var userId = User.FindFirstValue(ClaimTypes.NameIdentifier);
            var loggedInEmail = User.FindFirstValue(ClaimTypes.Email)
                                ?? User.FindFirstValue("email")
                                ?? User.Identity?.Name;

            if (string.IsNullOrWhiteSpace(userId))
            {
                return Unauthorized(new
                {
                    message = "تعذر تحديد المستخدم الحالي."
                });
            }

            try
            {
                var url = BuildUri(_client, "building");

                var jsonOptions = new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
                    WriteIndented = true
                };

                var json = JsonSerializer.Serialize(request, jsonOptions);

                using var content = new StringContent(
                    json,
                    Encoding.UTF8,
                    "application/json");

                _logger.LogInformation(
                    "Creating building for site user {UserId}, email {Email}",
                    userId,
                    loggedInEmail);

                using var response = await _client.PostAsync(url, content);
                var body = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    return StatusCode((int)response.StatusCode, new
                    {
                        status = (int)response.StatusCode,
                        message = body
                    });
                }

                using var document = JsonDocument.Parse(body);
                var root = document.RootElement;

                if (!root.TryGetProperty("data", out var data) ||
                    data.ValueKind != JsonValueKind.Object ||
                    !data.TryGetProperty("id", out var idElement))
                {
                    _logger.LogError(
                        "External API created a building but returned no data.id.");

                    return StatusCode(502, new
                    {
                        message = "تم إنشاء المبنى خارجيًا، لكن تعذر قراءة معرّفه."
                    });
                }

                var buildingId = idElement.GetString();

                if (string.IsNullOrWhiteSpace(buildingId))
                {
                    return StatusCode(502, new
                    {
                        message = "معرّف المبنى المُعاد من الخدمة الخارجية فارغ."
                    });
                }

                // ربط المبنى بحساب الموقع الذي رسمه
                var mapping = new BuildingCreatorMapping
                {
                    BuildingId = buildingId,
                    UserId = userId,
                    CreatedAt = DateTime.UtcNow
                };

                _db.BuildingCreatorMappings.Add(mapping);
                await _db.SaveChangesAsync();

                // إعادة استجابة الـ API الأصلية
                return Content(body, "application/json");
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Error creating building");

                return StatusCode(500, new
                {
                    status = 500,
                    message = "حدث خطأ أثناء إنشاء المبنى أو حفظ ربطه بالمستخدم."
                });
            }
        }


        [Authorize(Roles = "Admin")]
        [HttpPut("update-building")]
        public async Task<IActionResult> UpdateBuilding(
            [FromBody] BuildingUpdateRequest request)
        {
            if (request == null || string.IsNullOrWhiteSpace(request.Id))
            {
                return BadRequest(new
                {
                    status = 400,
                    message = "Invalid request payload."
                });
            }

            try
            {
                bool isApproved = string.Equals(
                    request.Status,
                    "approved",
                    StringComparison.OrdinalIgnoreCase
                );

                string? postal = request.Feature?.Properties?.Postal;

                double latitude = 0;
                double longitude = 0;

                bool shouldInsertPostal = false;

                // =========================================
                // 1. استخراج الرمز البريدي عند الموافقة فقط
                // =========================================
                if (isApproved)
                {
                    if (request.Feature?.Geometry == null)
                    {
                        return BadRequest(new
                        {
                            message = "Building geometry is missing."
                        });
                    }

                    var center = GetBuildingCenter(request.Feature.Geometry);

                    if (center == null)
                    {
                        return BadRequest(new
                        {
                            message = "تعذر استخراج إحداثيات المبنى."
                        });
                    }

                    latitude = center.Value.Latitude;
                    longitude = center.Value.Longitude;

                    // =========================================
                    // 2. المحاولة الأولى: API Reverse Geocode
                    // =========================================
                    postal = null;

                    try
                    {
                        var reverseUrl = BuildUri(
                            _client,
                            $"geo/reverse-geocode?latitude={latitude.ToString(CultureInfo.InvariantCulture)}&longitude={longitude.ToString(CultureInfo.InvariantCulture)}"
                        );

                        using var reverseResponse = await _client.GetAsync(reverseUrl);

                        if (reverseResponse.IsSuccessStatusCode)
                        {
                            var reverseJson =
                                await reverseResponse.Content.ReadAsStringAsync();

                            using var reverseDoc = JsonDocument.Parse(reverseJson);

                            if (reverseDoc.RootElement.TryGetProperty(
                                "data", out var data) &&
                                data.ValueKind == JsonValueKind.Object &&
                                data.TryGetProperty("postal", out var postalElement))
                            {
                                postal = postalElement.ValueKind == JsonValueKind.String
                                    ? postalElement.GetString()
                                    : postalElement.ToString();
                            }
                        }
                        else
                        {
                            _logger.LogWarning(
                                "Reverse geocode returned {StatusCode} for building {Id}",
                                reverseResponse.StatusCode,
                                request.Id
                            );
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(
                            ex,
                            "Reverse geocode failed for building {Id}",
                            request.Id
                        );
                    }

                    postal = NormalizePostal(postal);

                    // =========================================
                    // 3. إذا API لم يرجع رمزاً معروفاً فقط،
                    //    نبحث في جدول Postals
                    // =========================================
                    if (string.IsNullOrWhiteSpace(postal))
                    {
                        _logger.LogInformation(
                            "API returned unknown postal. Searching Postals table for building {Id}",
                            request.Id
                        );

                        // لا نحمّل بيانات غير ضرورية
                        var records = await _db.Postals
                            .AsNoTracking()
                            .Where(p =>
                                p.Postal1 != null &&
                                p.Latitude != null &&
                                p.Longitude != null &&
                                p.Latitude != "" &&
                                p.Longitude != "")
                            .Select(p => new
                            {
                                p.Postal1,
                                p.Latitude,
                                p.Longitude
                            })
                            .ToListAsync();

                        double minDistance = double.MaxValue;
                        string? nearestPostal = null;

                        foreach (var record in records)
                        {
                            if (!double.TryParse(
                                record.Latitude,
                                NumberStyles.Float,
                                CultureInfo.InvariantCulture,
                                out double recordLat))
                                continue;

                            if (!double.TryParse(
                                record.Longitude,
                                NumberStyles.Float,
                                CultureInfo.InvariantCulture,
                                out double recordLon))
                                continue;

                            string? candidatePostal = NormalizePostal(record.Postal1);

                            if (string.IsNullOrWhiteSpace(candidatePostal))
                                continue;

                            double distance = CalculateDistanceMeters(
                                latitude,
                                longitude,
                                recordLat,
                                recordLon
                            );

                            if (distance < minDistance)
                            {
                                minDistance = distance;
                                nearestPostal = candidatePostal;
                            }
                        }

                        // عدّل المسافة حسب طبيعة توزيع إحداثيات Postals
                        const double maxDistanceMeters = 500;

                        if (minDistance <= maxDistanceMeters)
                        {
                            postal = nearestPostal;

                            _logger.LogInformation(
                                "Postal {Postal} found in Postals table. Distance: {Distance} meters",
                                postal,
                                minDistance
                            );

                            // هذا الرمز موجود مسبقاً في الجدول،
                            // لذلك لا نحتاج لإضافته مرة أخرى.
                            shouldInsertPostal = false;
                        }
                    }
                    else
                    {
                        // API أعاد رمزاً معروفاً.
                        // نحتاج إضافته إلى Postals إذا لم يكن موجوداً.
                        shouldInsertPostal = true;
                    }

                    // =========================================
                    // 4. التحقق النهائي من الرمز
                    // =========================================
                    if (string.IsNullOrWhiteSpace(postal))
                    {
                        _logger.LogWarning(
                            "Building {Id} cannot be approved because no postal code was found.",
                            request.Id
                        );

                        return Conflict(new
                        {
                            success = false,
                            code = "POSTAL_NOT_FOUND",
                            message = "لا يمكن قبول المبنى لعدم توفر رمز بريدي.",
                            buildingId = request.Id
                        });
                    }

                    request.Feature.Properties ??= new PropertiesData();
                    request.Feature.Properties.Postal = postal;
                }

                // =========================================
               
                var url = BuildUri(_client, "building");

                var jsonOptions = new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
                };

                var json = JsonSerializer.Serialize(request, jsonOptions);

                using var content = new StringContent(
                    json,
                    Encoding.UTF8,
                    "application/json"
                );

                using var response = await _client.PutAsync(url, content);

                var body = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    _logger.LogError(
                        "Building update failed. Status: {Status}, Body: {Body}",
                        response.StatusCode,
                        body
                    );

                    return StatusCode((int)response.StatusCode, new
                    {
                        status = (int)response.StatusCode,
                        message = body
                    });
                }

                // =========================================
                // 6. إضافة الرمز الجديد إلى Postals مرة واحدة
                // =========================================
                if (isApproved && shouldInsertPostal)
                {
                    try
                    {
                        // فحص سريع قبل الإضافة
                        bool exists = await _db.Postals
                            .AnyAsync(p => p.Postal1 == postal);

                        if (!exists)
                        {
                            var newPostal = new Postal
                            {
                                Postal1 = postal,
                                Latitude = latitude.ToString(
                                    CultureInfo.InvariantCulture
                                ),
                                Longitude = longitude.ToString(
                                    CultureInfo.InvariantCulture
                                )
                            };

                            _db.Postals.Add(newPostal);

                            await _db.SaveChangesAsync();

                            _logger.LogInformation(
                                "New postal {Postal} inserted successfully.",
                                postal
                            );
                        }
                        else
                        {
                            _logger.LogInformation(
                                "Postal {Postal} already exists. Insert skipped.",
                                postal
                            );
                        }
                    }
                    catch (DbUpdateException ex)
                    {
                        // إذا أضاف طلب آخر الرمز بنفس اللحظة،
                        // يمنع Unique Index تكراره.
                        _db.ChangeTracker.Clear();

                        _logger.LogWarning(
                            ex,
                            "Postal {Postal} may already exist. Insert skipped.",
                            postal
                        );
                    }
                    catch (Exception ex)
                    {
                        _logger.LogError(
                            ex,
                            "Failed to insert postal {Postal}",
                            postal
                        );
                    }
                }

                return Content(body, "application/json");
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Error updating building {Id}",
                    request.Id
                );

                return StatusCode(500, new
                {
                    status = 500,
                    message = ex.Message,
                    details = ex.InnerException?.Message
                });
            }
        }


        // تنظيف الرمز البريدي
        private string? NormalizePostal(string? postal)
        {
            if (string.IsNullOrWhiteSpace(postal))
                return null;

            postal = postal.Trim();

            if (postal == "-" ||
                postal.Equals("null", StringComparison.OrdinalIgnoreCase) ||
                postal.Equals("unknown", StringComparison.OrdinalIgnoreCase) ||
                postal.Equals("غير معروف", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            return postal;
        }


        // حساب المسافة بين نقطتين بالمتر
        private double CalculateDistanceMeters(
            double lat1,
            double lon1,
            double lat2,
            double lon2)
        {
            const double earthRadius = 6371000;

            double dLat = (lat2 - lat1) * Math.PI / 180;
            double dLon = (lon2 - lon1) * Math.PI / 180;

            double a =
                Math.Sin(dLat / 2) * Math.Sin(dLat / 2) +
                Math.Cos(lat1 * Math.PI / 180) *
                Math.Cos(lat2 * Math.PI / 180) *
                Math.Sin(dLon / 2) * Math.Sin(dLon / 2);

            double c = 2 * Math.Atan2(
                Math.Sqrt(a),
                Math.Sqrt(1 - a)
            );

            return earthRadius * c;
        }




        [Authorize]
        [HttpDelete("delete-building")]
        public async Task<IActionResult> DeleteBuilding([FromQuery] string id, [FromBody] BuildingUpdateRequest request)
        {
            if (string.IsNullOrEmpty(id))
                return BadRequest(new { status = 400, message = "Missing building ID." });

            try
            {
                var url = BuildUri(_client, $"building?id={id}");

                var jsonOptions = new JsonSerializerOptions
                {
                    PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
                    DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
                    WriteIndented = true
                };

                var json = JsonSerializer.Serialize(request, jsonOptions);
                var content = new StringContent(json, Encoding.UTF8, "application/json");

                _logger.LogInformation("🗑 Sending DELETE to {url} with payload:\n{payload}", url, json);

                var response = await _client.DeleteAsync(url);
                var body = await response.Content.ReadAsStringAsync();

                _logger.LogInformation("🟢 Delete Response ({status}): {body}", response.StatusCode, body);

                if (!response.IsSuccessStatusCode)
                {
                    return StatusCode((int)response.StatusCode, new
                    {
                        status = (int)response.StatusCode,
                        message = body
                    });
                }

                return Ok(JsonSerializer.Deserialize<object>(body));
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Error deleting building");
                return StatusCode(500, new { status = 500, message = ex.Message });
            }
        }

        private (double Latitude, double Longitude)? GetBuildingCenter(
    BuildingCreateRequest request)
        {
            if (request.Geometry == null ||
                !string.Equals(
                    request.Geometry.Type,
                    "MultiPolygon",
                    StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }

            var coordinates = request.Geometry.Coordinates;

            if (coordinates == null ||
                coordinates.Count == 0 ||
                coordinates[0].Count == 0 ||
                coordinates[0][0].Count == 0)
            {
                return null;
            }

            var ring = coordinates[0][0];

            var points = ring
                .Where(p => p != null &&
                            p.Count >= 2 &&
                            double.IsFinite(p[0]) &&
                            double.IsFinite(p[1]))
                .ToList();

            if (points.Count == 0)
                return null;

            double longitude = points.Average(p => p[0]);
            double latitude = points.Average(p => p[1]);

            return (latitude, longitude);
        }

        private async Task<bool> IsDrawingZoneAllowed(
    BuildingCreateRequest request,
    string userId)
        {
            var center = GetBuildingCenter(request);

            if (center == null)
                return false;

            var latitude = center.Value.Latitude;
            var longitude = center.Value.Longitude;

            var url = BuildUri(
                _client,
                $"geo/reverse-geocode?latitude={latitude.ToString(System.Globalization.CultureInfo.InvariantCulture)}&longitude={longitude.ToString(System.Globalization.CultureInfo.InvariantCulture)}");

            using var response = await _client.GetAsync(url);

            if (!response.IsSuccessStatusCode)
                return false;

            var json = await response.Content.ReadAsStringAsync();

            using var document = JsonDocument.Parse(json);

            var root = document.RootElement;

            if (!root.TryGetProperty("data", out var data) ||
                !data.TryGetProperty("postal", out var postalElement))
                return false;

            var postal = postalElement.GetString();

            if (string.IsNullOrWhiteSpace(postal) ||
                postal.Length < 3 ||
                !int.TryParse(postal.Substring(0, 3), out var zoneNumber))
                return false;

            return await _db.Zones.AnyAsync(z =>
                z.Zone1 == zoneNumber &&
                z.MunicipalityId == userId);
        }



        [Authorize(Roles ="Admin")]
        [HttpPost("sync")]
        public async Task<IActionResult> SyncPostalCodes()
        {
            try
            {
                var url = "https://api.palcode.ps/postcode/sync";

                using var client = new HttpClient();
                client.DefaultRequestHeaders.Authorization =
                    new AuthenticationHeaderValue("Bearer", "eyJhbGciOiJIUzUxMiJ9.eyJzdWIiOiJraGFsZWQyQG1hcG5naW4uY29tIiwiaWF0IjoxNzU0NDM0MDkyLCJleHAiOjQ5MDgwMzQwOTJ9.i20nzRRHHLO1-4bjX37eCye_m9iJuPgbXoLwu-biuXtVpwXGBjYYU6xcsZShcjM_kq7bWBTUiQz54XL8JxOJWw");

                var response = await client.PostAsync(url, null);
                var body = await response.Content.ReadAsStringAsync();

                if (!response.IsSuccessStatusCode)
                {
                    return StatusCode((int)response.StatusCode, new
                    {
                        status = (int)response.StatusCode,
                        message = body
                    });
                }

                return Ok(new
                {
                    status = 200,
                    message = "Synchronization completed successfully",
                    data = JsonSerializer.Deserialize<object>(body)
                });
            }
            catch (Exception ex)
            {
                return StatusCode(500, new { status = 500, message = ex.Message });
            }
        }



        [Authorize(Roles = "Admin,Drawing")]
        [HttpGet("pending")]
        public async Task<IActionResult> PendingBuildingsGeoJson()
        {
            bool isAdmin = User.IsInRole("Admin");
            bool isDrawing = User.IsInRole("Drawing");

            if (!isAdmin && !isDrawing)
                return Forbid();

            var currentUserId = User.FindFirstValue(ClaimTypes.NameIdentifier);

            if (!isAdmin && string.IsNullOrWhiteSpace(currentUserId))
            {
                return Unauthorized(new
                {
                    message = "تعذر تحديد المستخدم الحالي."
                });
            }

            try
            {
                var response =
                    await _client.GetFromJsonAsync<ApiResponse<List<Building>>>("building");

                var buildings = response?.Data ?? new List<Building>();

                // المباني المعلقة فقط
                var pendingBuildings = buildings
                    .Where(b => string.Equals(
                        b.Status,
                        "pending",
                        StringComparison.OrdinalIgnoreCase))
                    .ToList();

                var pendingIds = pendingBuildings
                    .Where(b => !string.IsNullOrWhiteSpace(b.Id))
                    .Select(b => b.Id)
                    .Distinct()
                    .ToList();

                // ربط المباني بحسابات الموقع
                var mappings = await _db.BuildingCreatorMappings
                    .Where(m => pendingIds.Contains(m.BuildingId))
                    .ToListAsync();

                var mappingByBuildingId = mappings
                    .GroupBy(m => m.BuildingId)
                    .ToDictionary(g => g.Key, g => g.First());

                // Drawing يشاهد المباني المرتبطة بحسابه فقط
                if (!isAdmin)
                {
                    pendingBuildings = pendingBuildings
                        .Where(b =>
                            !string.IsNullOrWhiteSpace(b.Id) &&
                            mappingByBuildingId.TryGetValue(b.Id, out var mapping) &&
                            mapping.UserId == currentUserId)
                        .ToList();
                }

                if (pendingBuildings.Count == 0)
                {
                    return Ok(new
                    {
                        type = "FeatureCollection",
                        features = new List<object>()
                    });
                }

                // جلب مستخدمي الموقع
                var creatorUserIds = pendingBuildings
                    .Where(b =>
                        !string.IsNullOrWhiteSpace(b.Id) &&
                        mappingByBuildingId.ContainsKey(b.Id))
                    .Select(b => mappingByBuildingId[b.Id].UserId)
                    .Distinct()
                    .ToList();

                var users = await _db.AspNetUsers
                    .Where(u => creatorUserIds.Contains(u.Id))
                    .ToDictionaryAsync(u => u.Id);

                var features = new List<object>();

                foreach (var b in pendingBuildings)
                {
                    string? postal = b.Feature?.Properties?.Postal;

                    // بيانات منشئ المبنى القادمة من الخدمة الخارجية
                    string apiCreatorUsername = "";
                    string apiCreatorEmail = "";

                    try
                    {
                        var detailsResponse = await _client.GetAsync(
                            BuildUri(
                                _client,
                                $"building?id={Uri.EscapeDataString(b.Id)}"));

                        if (detailsResponse.IsSuccessStatusCode)
                        {
                            var json = await detailsResponse.Content.ReadAsStringAsync();

                            using var doc = JsonDocument.Parse(json);

                            if (doc.RootElement.TryGetProperty("data", out var data))
                            {
                                JsonElement buildingData = default;
                                bool found = false;

                                if (data.ValueKind == JsonValueKind.Array &&
                                    data.GetArrayLength() > 0)
                                {
                                    buildingData = data[0];
                                    found = true;
                                }
                                else if (data.ValueKind == JsonValueKind.Object)
                                {
                                    buildingData = data;
                                    found = true;
                                }

                                if (found)
                                {
                                    // استخراج الرمز البريدي
                                    if (buildingData.TryGetProperty("feature", out var feature) &&
                                        feature.TryGetProperty("properties", out var properties) &&
                                        properties.TryGetProperty("postal", out var postalProp))
                                    {
                                        postal = postalProp.ValueKind == JsonValueKind.String
                                            ? postalProp.GetString()
                                            : postalProp.ToString();
                                    }

                                    // استخراج اسم المستخدم وإيميله من createdBy
                                    if (buildingData.TryGetProperty("createdBy", out var createdBy) &&
                                        createdBy.ValueKind == JsonValueKind.Object)
                                    {
                                        if (createdBy.TryGetProperty("username", out var username))
                                            apiCreatorUsername = username.GetString() ?? "";

                                        if (createdBy.TryGetProperty("email", out var email))
                                            apiCreatorEmail = email.GetString() ?? "";
                                    }
                                }
                            }
                        }
                    }
                    catch (Exception ex)
                    {
                        _logger.LogWarning(
                            ex,
                            "Failed to read building details for {Id}",
                            b.Id);
                    }

                    // بيانات الحساب المحلي للموقع
                    string creatorUsername = "";
                    string creatorEmail = "";

                    if (mappingByBuildingId.TryGetValue(b.Id, out var creatorMapping) &&
                        users.TryGetValue(creatorMapping.UserId, out var creator))
                    {
                        creatorUsername = creator.UserName ?? "";
                        creatorEmail = creator.Email ?? "";
                    }

                    // إذا لم يوجد ربط محلي، استخدم بيانات createdBy من الـ API
                    if (string.IsNullOrWhiteSpace(creatorUsername))
                        creatorUsername = apiCreatorUsername;

                    if (string.IsNullOrWhiteSpace(creatorEmail))
                        creatorEmail = apiCreatorEmail;

                    features.Add(new
                    {
                        type = "Feature",
                        geometry = b.Feature?.Geometry,
                        properties = new
                        {
                            id = b.Id,
                            status = b.Status,
                            type = b.Feature?.Properties?.Type,
                            postalCode = postal,

                            // بيانات حساب الموقع أو منشئ المبنى في الـ API
                            creatorUsername,
                            creatorEmail,

                            // حقول إضافية للتوافق مع JavaScript
                            createdByUsername = apiCreatorUsername,
                            createdByEmail = apiCreatorEmail
                        }
                    });
                }

                return Ok(new
                {
                    type = "FeatureCollection",
                    features
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to load pending buildings");

                return StatusCode(500, new
                {
                    message = "تعذر تحميل المباني المعلقة."
                });
            }
        }



        [HttpGet("search")]
        public async Task<IActionResult> SearchPostalCode([FromQuery] string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return BadRequest(new { error = "Key parameter is required", message = "يرجى تقديم رمز بريدي للبحث" });
            }

            try
            {
                _logger.LogInformation("🔍 Searching postal code: {key}", key);

                var httpClient = _httpClientFactory.CreateClient("PostalAPI");
                httpClient.DefaultRequestHeaders.Remove("User-Agent");
                httpClient.DefaultRequestHeaders.Add("User-Agent", "PostalCodeProxy/1.0");
                httpClient.DefaultRequestHeaders.Remove("Accept-Language");
                httpClient.DefaultRequestHeaders.Add("Accept-Language", "ar,en");

                var relative = $"geo/search?key={Uri.EscapeDataString(key)}";
                var requestUri = BuildUri(httpClient, relative);

                _logger.LogInformation("📡 Making request to: {uri}", requestUri);
                _logger.LogInformation("📋 Headers: {headers}", string.Join(", ", httpClient.DefaultRequestHeaders.Select(h => $"{h.Key}: {string.Join(", ", h.Value)}")));

                var response = await httpClient.GetAsync(requestUri);

                _logger.LogInformation("📡 API Response Status: {status}", response.StatusCode);

                if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
                {
                    _logger.LogError("🚫 Forbidden - Authentication issue");
                    return StatusCode(403, new
                    {
                        error = "Authentication failed",
                        message = "خطأ في التوثيق - مفتاح API غير صحيح أو منتهي الصلاحية",
                        details = "The API key might be expired or invalid",
                        suggestion = "Check your JWT token in Program.cs",
                        endpoint = relative
                    });
                }

                if (!response.IsSuccessStatusCode)
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    _logger.LogError("❌ API Error: {status} - {content}", response.StatusCode, errorContent);

                    return StatusCode((int)response.StatusCode, new
                    {
                        error = $"External API error: {response.StatusCode}",
                        message = "خطأ في استدعاء API الخارجي",
                        details = errorContent,
                        endpoint = relative,
                        statusCode = (int)response.StatusCode
                    });
                }

                var jsonContent = await response.Content.ReadAsStringAsync();
                _logger.LogInformation("✅ Postal search successful, response length: {len}", jsonContent.Length);

                var jsonDocument = JsonDocument.Parse(jsonContent);
                return Ok(jsonDocument.RootElement);
            }
            catch (HttpRequestException ex) when (ex.Message.Contains("SSL", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase))
            {
                _logger.LogError(ex, "🔒 SSL error while searching postal code: {key}", key);
                return StatusCode(502, new
                {
                    error = "SSL connection error",
                    message = "خطأ في الاتصال الآمن - مشكلة في شهادة SSL",
                    details = ex.Message,
                    suggestion = "تحقق من إعدادات الشبكة أو جرب HTTP بدلاً من HTTPS"
                });
            }
            catch (HttpRequestException ex)
            {
                _logger.LogError(ex, "❌ Network error while searching postal code: {key}", key);
                return StatusCode(503, new
                {
                    error = "Network error",
                    message = "خطأ في الشبكة - تحقق من الاتصال",
                    details = ex.Message
                });
            }
            catch (TaskCanceledException ex)
            {
                _logger.LogError(ex, "⏱️ Timeout while searching postal code: {key}", key);
                return StatusCode(408, new
                {
                    error = "Request timeout",
                    message = "انتهت مهلة الطلب - الخادم لا يستجيب",
                    details = ex.Message
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "💥 Unexpected error while searching postal code: {key}", key);
                return StatusCode(500, new
                {
                    error = "Internal server error",
                    message = "خطأ داخلي في الخادم",
                    details = ex.Message
                });
            }
        }

        /// <summary>
        /// Search for places
        /// </summary>
        [HttpGet("place-search")]
        public async Task<IActionResult> SearchPlace([FromQuery] string key)
        {
            if (string.IsNullOrWhiteSpace(key))
            {
                return BadRequest(new { error = "Key parameter is required", message = "يرجى تقديم اسم مكان للبحث" });
            }

            try
            {
                _logger.LogInformation("🏘️ Searching place: {key}", key);

                var httpClient = _httpClientFactory.CreateClient("PostalAPI");
                httpClient.DefaultRequestHeaders.Remove("User-Agent");
                httpClient.DefaultRequestHeaders.Add("User-Agent", "PostalCodeProxy/1.0");
                httpClient.DefaultRequestHeaders.Remove("Accept-Language");
                httpClient.DefaultRequestHeaders.Add("Accept-Language", "ar,en");

                var requestUri = BuildUri(httpClient, $"geo/place-search?key={Uri.EscapeDataString(key)}");
                var response = await httpClient.GetAsync(requestUri);

                _logger.LogInformation("📡 API Response Status: {status}", response.StatusCode);

                if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
                {
                    return StatusCode(403, new
                    {
                        error = "Authentication failed",
                        message = "خطأ في التوثيق - مفتاح API غير صحيح",
                        details = "JWT token authentication failed"
                    });
                }

                if (!response.IsSuccessStatusCode)
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    _logger.LogError("❌ API Error: {status} - {content}", response.StatusCode, errorContent);

                    return StatusCode((int)response.StatusCode, new
                    {
                        error = $"External API error: {response.StatusCode}",
                        message = "خطأ في استدعاء API الخارجي",
                        details = errorContent
                    });
                }

                var jsonContent = await response.Content.ReadAsStringAsync();
                _logger.LogInformation("✅ Place search successful, response length: {len}", jsonContent.Length);

                var jsonDocument = JsonDocument.Parse(jsonContent);
                return Ok(jsonDocument.RootElement);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "💥 Error while searching place: {key}", key);
                return StatusCode(500, new
                {
                    error = "Internal server error",
                    message = "خطأ داخلي في الخادم",
                    details = ex.Message
                });
            }
        }

        /// <summary>
        /// Reverse geocoding for postal codes
        /// </summary>
        //[HttpGet("reverse-geocode")]
        //public async Task<IActionResult> ReverseGeocodePostal([FromQuery] double latitude, [FromQuery] double longitude)
        //{
        //    try
        //    {
        //        _logger.LogInformation("🔄 Postal reverse geocoding: {lat}, {lon}", latitude, longitude);

        //        var httpClient = _httpClientFactory.CreateClient("PostalAPI");
        //        httpClient.DefaultRequestHeaders.Remove("User-Agent");
        //        httpClient.DefaultRequestHeaders.Add("User-Agent", "PostalCodeProxy/1.0");

        //        var requestUri = BuildUri(httpClient, $"geo/reverse-geocode?latitude={latitude}&longitude={longitude}");
        //        var response = await httpClient.GetAsync(requestUri);

        //        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
        //        {
        //            return StatusCode(403, new
        //            {
        //                error = "Authentication failed",
        //                message = "خطأ في التوثيق للجيوكودينج العكسي"
        //            });
        //        }

        //        if (!response.IsSuccessStatusCode)
        //        {
        //            var errorContent = await response.Content.ReadAsStringAsync();
        //            return StatusCode((int)response.StatusCode, new
        //            {
        //                error = $"External API error: {response.StatusCode}",
        //                message = "خطأ في الجيوكودينج العكسي",
        //                details = errorContent
        //            });
        //        }

        //        var jsonContent = await response.Content.ReadAsStringAsync();
        //        var jsonDocument = JsonDocument.Parse(jsonContent);
        //        return Ok(jsonDocument.RootElement);
        //    }
        //    catch (Exception ex)
        //    {
        //        _logger.LogError(ex, "💥 Error in postal reverse geocoding: {lat}, {lon}", latitude, longitude);
        //        return StatusCode(500, new
        //        {
        //            error = "Internal server error",
        //            message = "خطأ في الجيوكودينج العكسي",
        //            details = ex.Message
        //        });
        //    }
        //}

        ///// <summary>
        ///// Reverse geocoding for places
        ///// </summary>
        //[HttpGet("place-reverse-geocode")]
        //public async Task<IActionResult> ReverseGeocodePlace([FromQuery] double latitude, [FromQuery] double longitude)
        //{
        //    try
        //    {
        //        _logger.LogInformation("🏘️ Place reverse geocoding: {lat}, {lon}", latitude, longitude);

        //        var httpClient = _httpClientFactory.CreateClient("PostalAPI");
        //        httpClient.DefaultRequestHeaders.Remove("User-Agent");
        //        httpClient.DefaultRequestHeaders.Add("User-Agent", "PostalCodeProxy/1.0");

        //        var requestUri = BuildUri(httpClient, $"geo/place-reverse-geocode?latitude={latitude}&longitude={longitude}");
        //        var response = await httpClient.GetAsync(requestUri);

        //        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
        //        {
        //            return StatusCode(403, new
        //            {
        //                error = "Authentication failed",
        //                message = "خطأ في التوثيق للجيوكودينج العكسي للأماكن"
        //            });
        //        }

        //        if (!response.IsSuccessStatusCode)
        //        {
        //            var errorContent = await response.Content.ReadAsStringAsync();
        //            return StatusCode((int)response.StatusCode, new
        //            {
        //                error = $"External API error: {response.StatusCode}",
        //                message = "خطأ في الجيوكودينج العكسي للأماكن",
        //                details = errorContent
        //            });
        //        }

        //        var jsonContent = await response.Content.ReadAsStringAsync();
        //        var jsonDocument = JsonDocument.Parse(jsonContent);
        //        return Ok(jsonDocument.RootElement);
        //    }
        //    catch (Exception ex)
        //    {
        //        _logger.LogError(ex, "💥 Error in place reverse geocoding: {lat}, {lon}", latitude, longitude);
        //        return StatusCode(500, new
        //        {
        //            error = "Internal server error",
        //            message = "خطأ في الجيوكودينج العكسي للأماكن",
        //            details = ex.Message
        //        });
        //    }
        //}

        /// <summary>
        /// Autocomplete for place names
        /// </summary>
        //[HttpGet("place-autocomplete")]
        //public async Task<IActionResult> PlaceAutocomplete([FromQuery] string key)
        //{
        //    if (string.IsNullOrWhiteSpace(key))
        //    {
        //        return BadRequest(new { error = "Key parameter is required", message = "يرجى تقديم نص للإكمال التلقائي" });
        //    }

        //    try
        //    {
        //        _logger.LogInformation("🔍 Place autocomplete: {key}", key);

        //        var httpClient = _httpClientFactory.CreateClient("PostalAPI");
        //        httpClient.DefaultRequestHeaders.Remove("User-Agent");
        //        httpClient.DefaultRequestHeaders.Add("User-Agent", "PostalCodeProxy/1.0");

        //        var requestUri = BuildUri(httpClient, $"geo/place-autocomplete?key={Uri.EscapeDataString(key)}");
        //        var response = await httpClient.GetAsync(requestUri);

        //        if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
        //        {
        //            return StatusCode(403, new
        //            {
        //                error = "Authentication failed",
        //                message = "خطأ في التوثيق للإكمال التلقائي"
        //            });
        //        }

        //        if (!response.IsSuccessStatusCode)
        //        {
        //            var errorContent = await response.Content.ReadAsStringAsync();
        //            return StatusCode((int)response.StatusCode, new
        //            {
        //                error = $"External API error: {response.StatusCode}",
        //                message = "خطأ في الإكمال التلقائي",
        //                details = errorContent
        //            });
        //        }

        //        var jsonContent = await response.Content.ReadAsStringAsync();
        //        var jsonDocument = JsonDocument.Parse(jsonContent);
        //        return Ok(jsonDocument.RootElement);
        //    }
        //    catch (Exception ex)
        //    {
        //        _logger.LogError(ex, "💥 Error in place autocomplete: {key}", key);
        //        return StatusCode(500, new
        //        {
        //            error = "Internal server error",
        //            message = "خطأ في الإكمال التلقائي",
        //            details = ex.Message
        //        });
        //    }
        //}

        /// <summary>
        /// Health check
        /// </summary>
        [HttpGet("health")]
        public async Task<IActionResult> HealthCheck()
        {
            try
            {
                var httpClient = _httpClientFactory.CreateClient("PostalAPI");
                httpClient.DefaultRequestHeaders.Remove("User-Agent");
                httpClient.DefaultRequestHeaders.Add("User-Agent", "PostalCodeProxy/1.0");

                var testResponse = await httpClient.GetAsync(BuildUri(httpClient, "geo/search?key=test"));

                var healthStatus = new
                {
                    status = testResponse.IsSuccessStatusCode ? "healthy" : "degraded",
                    message = "Palestinian Postal Code Proxy API is running",
                    timestamp = DateTime.UtcNow,
                    version = "1.0.2",
                    externalApiStatus = testResponse.IsSuccessStatusCode ? "connected" : "error",
                    externalApiStatusCode = (int)testResponse.StatusCode,
                    baseUrl = httpClient.BaseAddress?.ToString(),
                    authTokenPresent = httpClient.DefaultRequestHeaders.Contains("Authorization"),
                    authTokenLength = httpClient.DefaultRequestHeaders.Authorization?.Parameter?.Length ?? 0
                };

                if (testResponse.StatusCode == System.Net.HttpStatusCode.Forbidden)
                {
                    return Ok(new
                    {
                        status = "degraded",
                        message = "Proxy is running but authentication failed",
                        timestamp = DateTime.UtcNow,
                        version = "1.0.2",
                        externalApiStatus = "auth_failed",
                        externalApiStatusCode = 403,
                        error = "JWT token authentication failed",
                        suggestion = "Check if the JWT token is valid and not expired"
                    });
                }

                return Ok(healthStatus);
            }
            catch (Exception ex)
            {
                return Ok(new
                {
                    status = "degraded",
                    message = "Proxy API is running but external API is unreachable",
                    timestamp = DateTime.UtcNow,
                    version = "1.0.2",
                    externalApiStatus = "unreachable",
                    error = ex.Message
                });
            }
        }

        /// <summary>
        /// Test authentication
        /// </summary>
        [HttpGet("test-auth")]
        public async Task<IActionResult> TestAuth()
        {
            try
            {
                var httpClient = _httpClientFactory.CreateClient("PostalAPI");
                httpClient.DefaultRequestHeaders.Remove("User-Agent");
                httpClient.DefaultRequestHeaders.Add("User-Agent", "PostalCodeProxy/1.0");

                _logger.LogInformation("🔐 Testing authentication with external API");
                _logger.LogInformation("📋 Auth header present: {present}", httpClient.DefaultRequestHeaders.Contains("Authorization"));
                _logger.LogInformation("📋 Base URL: {base}", httpClient.BaseAddress);

                var response = await httpClient.GetAsync(BuildUri(httpClient, "geo/search?key=6009353"));

                var authTestResult = new
                {
                    auth_status = response.IsSuccessStatusCode ? "valid" : "invalid",
                    status_code = (int)response.StatusCode,
                    status_description = response.StatusCode.ToString(),
                    message = response.IsSuccessStatusCode ? "Authentication successful" : "Authentication failed",
                    base_url = httpClient.BaseAddress?.ToString(),
                    timestamp = DateTime.UtcNow,
                    headers_sent = httpClient.DefaultRequestHeaders.Select(h => $"{h.Key}: {(h.Key == "Authorization" ? "[REDACTED]" : string.Join(", ", h.Value))}")
                };

                if (response.StatusCode == System.Net.HttpStatusCode.Forbidden)
                {
                    var errorContent = await response.Content.ReadAsStringAsync();
                    return Ok(new
                    {
                        auth_status = "failed",
                        status_code = 403,
                        message = "JWT token is invalid or expired",
                        error_details = errorContent,
                        suggestion = "Get a new JWT token from the API provider",
                        timestamp = DateTime.UtcNow
                    });
                }

                return Ok(authTestResult);
            }
            catch (Exception ex)
            {
                return Ok(new
                {
                    auth_status = "error",
                    message = "Authentication test failed",
                    error = ex.Message,
                    timestamp = DateTime.UtcNow
                });
            }
        }

        /// <summary>
        /// Test SSL connection
        /// </summary>
        [HttpGet("test-ssl")]
        public async Task<IActionResult> TestSSL()
        {
            try
            {
                var httpClient = _httpClientFactory.CreateClient("PostalAPI");
                var response = await httpClient.GetAsync(BuildUri(httpClient, "geo/search?key=test"));

                return Ok(new
                {
                    ssl_status = "working",
                    status_code = (int)response.StatusCode,
                    message = response.StatusCode == System.Net.HttpStatusCode.Forbidden ?
                        "SSL works but authentication failed" : "SSL connection successful",
                    base_url = httpClient.BaseAddress?.ToString(),
                    timestamp = DateTime.UtcNow
                });
            }
            catch (HttpRequestException ex) when (ex.Message.Contains("SSL", StringComparison.OrdinalIgnoreCase) || ex.Message.Contains("certificate", StringComparison.OrdinalIgnoreCase))
            {
                return Ok(new
                {
                    ssl_status = "failed",
                    error = ex.Message,
                    message = "SSL connection failed - but bypass should handle this",
                    suggestion = "Check if SSL bypass is properly configured in Program.cs",
                    timestamp = DateTime.UtcNow
                });
            }
            catch (Exception ex)
            {
                return Ok(new
                {
                    ssl_status = "unknown_error",
                    error = ex.Message,
                    message = "Connection test failed",
                    type = ex.GetType().Name,
                    timestamp = DateTime.UtcNow
                });
            }
        }
        [HttpPost("execute-conversion")]
        public async Task<IActionResult> ExecuteGeomConversion([FromQuery] bool usePointOnSurface = true)
        {
            try
            {
                var connStr = _config.GetConnectionString("IdentityContextConnection");
                if (string.IsNullOrWhiteSpace(connStr))
                    return StatusCode(500, new { status = 500, message = "Database connection string not found." });

                var src = ProjectionInfo.FromEpsgCode(28191);
                var dst = ProjectionInfo.FromEpsgCode(4326);

                // ✅ هذا هو المهم: يقرأ EWKB (الذي عندك يبدأ بـ 0106000020...)
                var ewkbReader = new PostGisReader();

                int updatedRows = 0;
                int skipped = 0;

                await using var readConn = new SqlConnection(connStr);
                await readConn.OpenAsync();

                await using var writeConn = new SqlConnection(connStr);
                await writeConn.OpenAsync();

                var updateSql = @"
            UPDATE [PostCodeDB].[dbo].[Postals]
            SET latitude=@lat, longitude=@lon
            WHERE Id=@id;";

                await using var updateCmd = new SqlCommand(updateSql, writeConn);
                updateCmd.CommandTimeout = 300;
                updateCmd.Parameters.Add("@lat", SqlDbType.Float);
                updateCmd.Parameters.Add("@lon", SqlDbType.Float);
                updateCmd.Parameters.Add("@id", SqlDbType.Int);

                var selectSql = @"
            SELECT Id, geom
            FROM [PostCodeDB].[dbo].[Postals]
            WHERE geom IS NOT NULL
              AND Id >= 28533
              AND (latitude IS NULL OR longitude IS NULL);";

                await using var selectCmd = new SqlCommand(selectSql, readConn);
                selectCmd.CommandTimeout = 300;

                await using var reader = await selectCmd.ExecuteReaderAsync(CommandBehavior.SequentialAccess);

                while (await reader.ReadAsync())
                {
                    int id = reader.GetInt32(0);

                    if (reader.IsDBNull(1))
                    {
                        skipped++;
                        continue;
                    }

                    string hexGeom = reader.GetString(1);

                    if (string.IsNullOrWhiteSpace(hexGeom))
                    {
                        skipped++;
                        continue;
                    }

                    hexGeom = hexGeom.Trim();

                    // إزالة 0x + إزالة أي مسافات/أسطر داخل النص
                    if (hexGeom.StartsWith("0x", StringComparison.OrdinalIgnoreCase))
                        hexGeom = hexGeom.Substring(2);

                    hexGeom = Regex.Replace(hexGeom, @"\s+", "");

                    // لازم طول الهكس يكون زوجي
                    if (hexGeom.Length % 2 != 0)
                    {
                        skipped++;
                        continue;
                    }

                    byte[] bytes;
                    try
                    {
                        bytes = Convert.FromHexString(hexGeom);
                    }
                    catch
                    {
                        skipped++;
                        continue;
                    }

                    NtsGeometry geom;
                    try
                    {
                        // ✅ PostGIS Reader يقرأ EWKB
                        geom = ewkbReader.Read(bytes);
                    }
                    catch
                    {
                        skipped++;
                        continue;
                    }

                    if (geom == null || geom.IsEmpty)
                    {
                        skipped++;
                        continue;
                    }

                    NtsPoint point = usePointOnSurface ? geom.PointOnSurface : geom.Centroid;
                    if (point == null || point.IsEmpty)
                    {
                        skipped++;
                        continue;
                    }

                    double[] xy = { point.X, point.Y };
                    Reproject.ReprojectPoints(xy, null, src, dst, 0, 1);

                    double lon = xy[0];
                    double lat = xy[1];

                    if (lat < -90 || lat > 90 || lon < -180 || lon > 180)
                    {
                        skipped++;
                        continue;
                    }

                    updateCmd.Parameters["@lat"].Value = lat;
                    updateCmd.Parameters["@lon"].Value = lon;
                    updateCmd.Parameters["@id"].Value = id;

                    updatedRows += await updateCmd.ExecuteNonQueryAsync();
                }

                return Ok(new
                {
                    status = 200,
                    message = "Geom conversion executed successfully.",
                    updated = updatedRows,
                    skipped
                });
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "❌ Error executing geom conversion.");
                return StatusCode(500, new { status = 500, message = ex.Message });
            }
        }


    }

}
