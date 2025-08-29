using Microsoft.AspNetCore.Authentication.Cookies;
using Microsoft.AspNetCore.Authentication.Google;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.EntityFrameworkCore;
using RankMonkey.Components;
using RankMonkey.Config;
using RankMonkey.Data;
using RankMonkey.Exceptions;
using RankMonkey.Mapping;
using RankMonkey.Services;
using AuthenticationService = RankMonkey.Services.AuthenticationService;


var builder = WebApplication.CreateBuilder(args);

var env = builder.Environment.EnvironmentName;

builder.Configuration
    .SetBasePath(Directory.GetCurrentDirectory())
    .AddJsonFile("appsettings.json", optional: false, reloadOnChange: true)
    .AddJsonFile($"appsettings.{env}.json", optional: true, reloadOnChange: true)
    .AddEnvironmentVariables()
    .AddUserSecrets<Program>();

var appConfig = builder.Configuration.Get<AppConfig>() ?? throw new Exception($"AppConfig not found for environment: {env}");

AddServices(builder.Services);

var app = builder.Build();

SetupRequestPipeline();

app.Run();
return;


void AddServices(IServiceCollection services)
{
    services.AddSingleton(appConfig);

    services.AddRazorComponents()
        .AddInteractiveServerComponents();

    services.AddEndpointsApiExplorer();
    services.AddSwaggerGen();

    services.AddAuthenticationCore();
    services.AddAuthentication(options =>
        {
            options.DefaultScheme = CookieAuthenticationDefaults.AuthenticationScheme;
            options.DefaultChallengeScheme = GoogleDefaults.AuthenticationScheme;
        })
        .AddCookie()
        .AddGoogle(options =>
        {
            options.ClientId = appConfig.Authentication.Google.ClientId;
            options.ClientSecret = appConfig.Authentication.Google.ClientSecret;
        });

    services.AddCascadingAuthenticationState();
    services.AddDbContext<ApplicationDbContext>(options =>
        options.UseSqlite(appConfig.ConnectionStrings.DefaultConnection));

    services.AddScoped<AuthenticationStateProvider, CustomAuthenticationStateProvider>();
    services.AddScoped<IUserService, UserService>();
    services.AddScoped<JwtService>();
    services.AddScoped<MetricsService>();
    services.AddScoped<RankingService>();
    services.AddScoped<AuthenticationService>();
    services.AddScoped<IAuthProvider, GoogleAuthProvider>();
    services.AddControllers();

    services.AddAutoMapper(typeof(MappingProfile));

    services.AddExceptionHandler<GlobalExceptionHandler>();

    services.AddHttpContextAccessor();
}


void SetupRequestPipeline()
{
    // Move these lines before any other middleware
    if (app.Environment.IsDevelopment())
    {
        app.UseDeveloperExceptionPage();
    }
    else
    {
        app.UseExceptionHandler("/Error");
        app.UseHsts();
    }

    app.UseHttpsRedirection();
    app.UseStaticFiles();
    app.UseRouting(); // Set up routing before authentication and authorization

    app.UseAuthentication();
    app.UseAuthorization();

    // Place UseAntiforgery after authentication and authorization
    app.UseAntiforgery();

    app.UseSwagger();
    app.UseSwaggerUI(c =>
    {
        c.SwaggerEndpoint("/swagger/v1/swagger.json", "RankMonkey API V1");
        c.RoutePrefix = "swagger-ui";
    });

    app.MapControllers();

    app.MapRazorComponents<App>()
        .AddInteractiveServerRenderMode();
}