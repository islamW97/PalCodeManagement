using Microsoft.AspNetCore.Identity;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.AspNetCore.Mvc.Razor;
using System.Net.Http.Headers;


using ZinnarApp.Data;
using PostalCode;
using PostalCode.Data;

var builder = WebApplication.CreateBuilder(args);

// ===================== DATABASE =====================
var connectionString = builder.Configuration.GetConnectionString("IdentityContextConnection")
    ?? throw new InvalidOperationException("Connection string 'IdentityContextConnection' not found.");

builder.Services.AddDbContext<IdentityContext>(o => o.UseSqlServer(connectionString));
builder.Services.AddDbContext<PostalCode.Data.ZinnarDbContext>(o => o.UseSqlServer(connectionString));

// ===================== IDENTITY =====================
builder.Services.AddIdentity<IdentityUser, IdentityRole>()
    .AddEntityFrameworkStores<IdentityContext>()
    .AddDefaultUI()
    .AddDefaultTokenProviders();

// ===================== API SETTINGS / HTTP CLIENT =====================
var apiSettings = builder.Configuration.GetSection("ApiSettings");
var baseUrl = apiSettings["BaseUrl"];
if (string.IsNullOrWhiteSpace(baseUrl))
    throw new InvalidOperationException("ApiSettings:BaseUrl is missing.");

var secret = apiSettings["Secret"];
var token = apiSettings["Token"];

// الاسم يجب أن يطابق الاستخدام في الكونترولرز: CreateClient("PostalAPI")
builder.Services.AddHttpClient("PostalAPI", client =>
{
    client.BaseAddress = new Uri(baseUrl, UriKind.Absolute); // مهم جداً
    if (!string.IsNullOrWhiteSpace(secret))
        client.DefaultRequestHeaders.Add("secret", secret);

    if (!string.IsNullOrWhiteSpace(token))
        client.DefaultRequestHeaders.Authorization =
            new AuthenticationHeaderValue("Bearer", token);

    client.DefaultRequestHeaders.Add("Accept", "application/json");
})
#if DEBUG
.ConfigurePrimaryHttpMessageHandler(() => new HttpClientHandler
{
    // لتجاوز مشاكل شهادات التطوير المحلية فقط
    ServerCertificateCustomValidationCallback =
        HttpClientHandler.DangerousAcceptAnyServerCertificateValidator
});
#else
;
#endif

var mapHeroSettings = builder.Configuration.GetSection("MapHero");
var mapHeroBaseUrl = mapHeroSettings["BaseUrl"] ?? "https://api.maphero.io";
var mapHeroToken = mapHeroSettings["Token"];

builder.Services.AddHttpClient("MapHeroAPI", client =>
{
    client.BaseAddress = new Uri(mapHeroBaseUrl, UriKind.Absolute);
    client.DefaultRequestHeaders.Add("Accept", "application/json");

    if (!string.IsNullOrWhiteSpace(mapHeroToken))
        client.DefaultRequestHeaders.Add("map-token", mapHeroToken);
});

// ===================== CORS =====================
builder.Services.AddCors(options =>
{
    options.AddPolicy("AllowAll", policy =>
    {
        policy
            .AllowAnyOrigin()   // مناسب طالما الواجهة لا تستخدم Credentials
            .AllowAnyHeader()
            .AllowAnyMethod();
    });
});

// ===================== MVC / API / Localization =====================
builder.Services.AddControllers(); // لتمكين [ApiController]
builder.Services.AddControllersWithViews()
    .AddViewLocalization(LanguageViewLocationExpanderFormat.Suffix)
    .AddDataAnnotationsLocalization();

builder.Services.AddRazorPages();

//builder.Services.AddLocalization(o => o.ResourcesPath = "Resources");
//var supportedCultures = new[] { new CultureInfo("ar"), new CultureInfo("en-US") };
//builder.Services.Configure<RequestLocalizationOptions>(options =>
//{
//    options.DefaultRequestCulture = new RequestCulture("ar");
//    options.SupportedCultures = supportedCultures;
//    options.SupportedUICultures = supportedCultures;
//});

// ===================== SESSION =====================
builder.Services.AddHttpContextAccessor();
builder.Services.AddSession();

// ===================== BUILD APP =====================
var app = builder.Build();

app.UseSession();
app.UseRequestLocalization(app.Services.GetRequiredService<IOptions<RequestLocalizationOptions>>().Value);

if (!app.Environment.IsDevelopment())
{
    app.UseExceptionHandler("/Home/Error");
    app.UseHsts();
}

app.UseHttpsRedirection();
app.UseStaticFiles();

app.UseRouting();

// فعّل CORS بين UseRouting و UseAuthorization
app.UseCors("AllowAll");

app.UseAuthorization();

// ===================== ROUTING =====================
// مسار MVC افتراضي (عدّله حسب صفحاتك)
app.MapControllerRoute(
    name: "default",
    pattern: "{controller=Map}/{action=Index}/{id?}");

// مهم: تمكين API Controllers (ذات [ApiController]/[Route])
app.MapControllers();

app.MapRazorPages();

app.Run();