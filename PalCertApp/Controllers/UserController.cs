using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using PostalCode.Models;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace PostalCode.Controllers
{
    [Authorize(Roles = "Admin")]
    public class UserController : Controller
    {
        private readonly HttpClient _client;

        public UserController(IHttpClientFactory factory)
        {
            _client = factory.CreateClient("PostalAPI");
            if (_client.BaseAddress is null)
                throw new InvalidOperationException("ApiClient BaseAddress is not set. Check Program.cs ApiClient registration.");
        }

        public async Task<IActionResult> Index()
        {
            var response = await _client.GetFromJsonAsync<ApiResponse<List<UserDto>>>("user");
            var users = response?.Data ?? new List<UserDto>();
            return View(users);
        }

        public IActionResult Create() => View();

        [HttpPost]
        public async Task<IActionResult> Create(UserDto user)
        {
            var response = await _client.PostAsJsonAsync("user", user);

            if (response.IsSuccessStatusCode)
            {
                TempData["Success"] = "User created successfully.";
                return RedirectToAction(nameof(Index));
            }

            ModelState.AddModelError("", "Error creating user.");
            return View(user);
        }

        public async Task<IActionResult> Delete(string id)
        {
            var response = await _client.DeleteAsync($"user/{id}");

            if (response.IsSuccessStatusCode)
            {
                TempData["Success"] = "User deleted successfully.";
                return RedirectToAction(nameof(Index));
            }

            return BadRequest("Failed to delete user.");
        }

        [HttpGet]
        public async Task<IActionResult> Edit(string id)
        {
            var response = await _client.GetAsync("user");
            if (!response.IsSuccessStatusCode)
                return NotFound();

            var json = await response.Content.ReadAsStringAsync();

            var result = JsonSerializer.Deserialize<ApiResponse<List<UserDto>>>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                UnknownTypeHandling = JsonUnknownTypeHandling.JsonElement
            });

            var user = result?.Data?.FirstOrDefault(u => u.Id == id);
            if (user == null)
                return NotFound();

            return View(user);
        }

        [HttpPost]
        public async Task<IActionResult> Edit(UserDto user)
        {
            var response = await _client.PutAsJsonAsync("user", user);

            if (response.IsSuccessStatusCode)
            {
                TempData["Success"] = "User updated successfully.";
                return RedirectToAction(nameof(Index));
            }

            ModelState.AddModelError("", "Failed to update user.");
            return View(user);
        }

        [HttpGet]
        public async Task<IActionResult> Details(string id)
        {
            var response = await _client.GetAsync("user");
            if (!response.IsSuccessStatusCode)
                return NotFound();

            var json = await response.Content.ReadAsStringAsync();

            var result = JsonSerializer.Deserialize<ApiResponse<List<UserDto>>>(json, new JsonSerializerOptions
            {
                PropertyNameCaseInsensitive = true,
                UnknownTypeHandling = JsonUnknownTypeHandling.JsonElement
            });

            var user = result?.Data?.FirstOrDefault(u => u.Id == id);
            if (user == null)
                return NotFound();

            return View(user);
        }
    }
}
